namespace C3dMcpBridge;

/// <summary>The engine refused an edit before doing anything because another one is running: safe to send again.</summary>
internal sealed class EditBusyException(string message) : InvalidOperationException(message);

/// <summary>
/// The only code path that changes a drawing. One call = one batch of operations = one document lock and ONE
/// transaction: either every operation succeeds and the batch is committed, or nothing is changed. dry_run executes
/// the same code and then rolls the transaction back, so validation can never drift from the real behaviour.
/// </summary>
internal static class EditEngine
{
    private const int MaxOperations = 500;

    private static readonly Dictionary<string, Func<EditContext, JsonElement, object>> Ops = new(StringComparer.OrdinalIgnoreCase);

    static EditEngine()
    {
        // AutoCAD
        ObjectOps.Register(Ops);
        DrawOps.Register(Ops);
        BlockOps.Register(Ops);
        DocumentOps.Register(Ops);
        CadOps.Register(Ops);
        SheetOps.Register(Ops);
        GeoOps.Register(Ops);
        // Civil 3D
        TerrainOps.Register(Ops);
        PointOps.Register(Ops);
        AssemblyOps.Register(Ops);
        SurfaceSetOps.Register(Ops);
        NetworkBulkOps.Register(Ops);
        AlignmentOps.Register(Ops);
        CorridorOps.Register(Ops);
        GravityOps.Register(Ops);
        NetworkEditOps.Register(Ops);
        DataOps.Register(Ops);
        PropertyOps.Register(Ops);
        ProvenanceOps.Register(Ops);
        TinOps.Register(Ops);
        AlignmentExtraOps.Register(Ops);
        CadExtraOps.Register(Ops);
        TextLabelOps.Register(Ops);
        StyleEditOps.Register(Ops);
        AlignmentGeometryOps.Register(Ops);
        CurveEditOps.Register(Ops);
        DisplayOps.Register(Ops);
        PublishOps.Register(Ops);
        DraftOps.Register(Ops);
        LabelPackOps.Register(Ops);
        SectionLabelOps.Register(Ops);
        SheetNetworkOps.Register(Ops);
        CorridorQtoOps.Register(Ops);
        CommandOps.Register(Ops);
        PressureOps.Register(Ops);
        StyleOps.Register(Ops);
        CivilOps.Register(Ops);
        GeometryOps.Register(Ops);
        ExtraOps.Register(Ops);
        ModelOps.Register(Ops);
        // File exchange (0.31)
        ExchangeOps.Register(Ops);
        TransmitOps.Register(Ops);
        MapExchangeOps.Register(Ops);
        LandXmlOps.Register(Ops);
        ImageOps.Register(Ops);
        ExportExtraOps.Register(Ops);
        BlockEditOps.Register(Ops);
    }

    public static List<string> OperationNames => Ops.Keys.OrderBy(k => k).ToList();

    // Main thread only. The permission dialog (and plotting) runs a nested message loop that can pump the bridge's
    // posted work, so a second edit could otherwise start inside the first one's dialog or transaction.
    private static bool _running;

    public static object Run(JsonElement p)
    {
        if (_running) throw new EditBusyException(EditRequests.BusyMessage);
        _running = true;
        try { return RunExclusive(p); }
        finally { _running = false; }
    }

    /// <summary>
    /// The document lock of an edit batch. Civil 3D refuses it while the user is inside a command or a dialog of this
    /// drawing (the bridge's work is pumped there too). Nothing has run at that point, so the caller gets words and a
    /// request that stays open for a resend, instead of a bare "eLockViolation" recorded as the edit's final result.
    /// </summary>
    private static DocumentLock LockForEdit(Document doc)
    {
        try { return doc.LockDocument(); }
        catch (Exception ex)
        {
            throw new EditBusyException(
                "Civil 3D cannot start an edit now: the drawing is locked by a command or a dialog that is open in Civil 3D " +
                $"({ErrorText(ex)}). Nothing was changed. Finish or cancel it there, then send this edit again with the same request_id.");
        }
    }

    private static object RunExclusive(JsonElement p)
    {
        var ops = NeedArr(p, "operations", MaxOperations);
        bool dryRun = BoolParam(p, "dry_run") ?? false;

        // 1. Check the shape of the request before the user is asked anything.
        var names = OperationNamesOf(ops);
        string summary = string.Join(", ", names.GroupBy(n => n, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.Count() > 1 ? $"{g.Count()} x {g.Key}" : g.Key));

        var target = DrawingTarget.Read(p);
        var requestId = DrawingTarget.ReadId(p, "request_id");
        var doc = target.RequireActive();
        if (doc.IsReadOnly) throw new InvalidOperationException("The active drawing is read-only.");

        // 2. The first edit of this drawing needs permission.
        if (WriteGate.Ensure(doc, summary + (dryRun ? "  (dry run)" : "")) is string denied)
            return new { applied = false, dryRun, permission = "not granted", reason = denied };

        target.RequireActive();

        // 3. Run every operation in one transaction; the first failure rolls everything back.
        var results = new List<object>();
        EditContext? context = null;
        object? failed = null;
        using (LockForEdit(doc))
        {
            target.RequireActive();
            // An earlier batch's after-commit work (Map 3D import, Publish) can leave another database as the working
            // database once it has returned; xref_attach then failed with eNotCurrentDatabase (live run 2 of 0.31).
            try { if (HostApplicationServices.WorkingDatabase != doc.Database) HostApplicationServices.WorkingDatabase = doc.Database; }
            catch { /* the commit will say what is wrong */ }
            try
            {
                using (var tr = doc.Database.TransactionManager.StartTransaction())
                {
                    var ctx = context = new EditContext { Doc = doc, Tr = tr };
                    for (int i = 0; i < ops.Count; i++)
                    {
                        ctx.OpIndex = i + 1;
                        try
                        {
                            results.Add(new { index = i + 1, op = names[i], result = Ops[names[i]](ctx, ops[i]) });
                        }
                        catch (Exception ex)
                        {
                            RunBeforeAbort(ctx);
                            tr.Abort();
                            string error = ErrorText(ex);
                            Audit.Write("edit_failed", new { requestId, drawing = doc.Name, dryRun, summary, failedAt = i + 1, op = names[i], error });
                            failed = new
                            {
                                applied = false, dryRun, failedAt = i + 1, op = names[i], error,
                                note = "Nothing was changed: the whole batch was rolled back.",
                                completedBeforeFailure = results, warnings = ctx.Warnings,
                            };
                            break;
                        }
                    }
                    if (failed == null)
                    {
                        if (dryRun) { RunBeforeAbort(ctx); tr.Abort(); }
                        else
                        {
                            try
                            {
                                // xref_attach (live run 3, after a Map 3D import) failed here with eNotCurrentDatabase: an
                                // operation can leave a side database (the xref's) as the working database. Put the drawing's
                                // back and say so, so a repeat is visible in the receipt.
                                BlockEditOps.RefreshEdited(ctx);
                                var working = HostApplicationServices.WorkingDatabase;
                                if (working != doc.Database)
                                {
                                    string other = "another database";
                                    try { other = string.IsNullOrEmpty(working?.Filename) ? other : Path.GetFileName(working!.Filename); } catch { }
                                    ctx.Warnings.Add($"before commit the working database was {other}; put back to the drawing");
                                    HostApplicationServices.WorkingDatabase = doc.Database;
                                }
                                tr.TransactionManager.QueueForGraphicsFlush();
                                tr.Commit();
                            }
                            catch (Exception ex)
                            {
                                // A commit that throws (an object left open, a reactor veto) used to leave this method as a
                                // bare exception: no receipt, no audit line, and the clean-up below skipped.
                                RunBeforeAbort(ctx);
                                try { tr.Abort(); } catch { /* the failed commit already ended the transaction */ }
                                string error = ErrorText(ex);
                                Audit.Write("edit_failed", new { requestId, drawing = doc.Name, dryRun, summary, failedAt = "commit", error });
                                failed = new
                                {
                                    applied = false, dryRun, failedAt = "commit", error,
                                    note = "Every operation ran but Civil 3D refused to commit the batch, so it was rolled back. " +
                                           "Read the drawing before sending the edit again (with a new request_id).",
                                    completedBeforeFailure = results, warnings = ctx.Warnings,
                                };
                            }
                        }
                    }
                }
            }
            finally
            {
                // "Whatever the outcome" includes an exception on the way out of the transaction.
                if (context != null) RunAfterEnd(context);
            }
        }
        if (failed != null) return failed;
        var done = context!;

        // 4. Saving and plotting cannot run inside the transaction; they follow the commit.
        bool afterCommitSucceeded = dryRun || RunAfterCommit(doc, target, done);

        Audit.Write(dryRun ? "edit_dry_run" : "edit_applied", new { requestId, drawing = doc.Name, summary, operations = ops.Count, warnings = done.Warnings.Count });
        return new
        {
            applied = !dryRun, dryRun, afterCommitSucceeded, drawing = Path.GetFileName(doc.Name), operations = ops.Count, results, warnings = done.Warnings,
            note = dryRun ? "Dry run: everything was executed and then rolled back; the drawing is unchanged."
                          : "Committed as one transaction (one UNDO step in Civil 3D).",
        };
    }

    private static List<string> OperationNamesOf(List<JsonElement> ops)
    {
        var names = new List<string>();
        for (int i = 0; i < ops.Count; i++)
        {
            if (ops[i].ValueKind != JsonValueKind.Object)
                throw new ArgumentException($"operation {i + 1} must be an object with an 'op' field.");
            string name = NeedStr(ops[i], "op");
            if (!Ops.ContainsKey(name))
                throw new ArgumentException($"operation {i + 1}: unknown op '{name}'. Available: {string.Join(", ", OperationNames)}");
            names.Add(name);
        }
        return names;
    }

    /// <summary>Undo what an abort does not (see EditContext.BeforeAbort), newest first; never throws.</summary>
    private static void RunBeforeAbort(EditContext ctx)
    {
        for (int i = ctx.BeforeAbort.Count - 1; i >= 0; i--)
        {
            try { ctx.BeforeAbort[i](); }
            catch (Exception ex) { ctx.Warn($"could not put a changed object back before the rollback ({ex.Message}); check it, or UNDO in Civil 3D."); }
        }
    }

    /// <summary>Clean-up that follows the transaction on every path (see EditContext.AfterEnd); never throws.</summary>
    private static void RunAfterEnd(EditContext ctx)
    {
        foreach (var work in ctx.AfterEnd)
        {
            try { work(); }
            catch (Exception ex) { ctx.Warnings.Add($"clean-up after the edit FAILED: {ex.GetType().Name}: {ex.Message}"); }
        }
    }

    private static bool RunAfterCommit(Document doc, DrawingTarget target, EditContext ctx)
    {
        try { doc.Editor.UpdateScreen(); } catch { /* cosmetic */ }
        if (ctx.AfterCommit.Count == 0) return true;
        bool succeeded = true;
        try
        {
            target.RequireActive();
            using var docLock = doc.LockDocument();
            foreach (var work in ctx.AfterCommit)
            {
                // Publish, the Map 3D engine and side databases can leave another database as the working database
                // (found live in 0.31: the next edit's commit failed with eNotCurrentDatabase); put the drawing's back.
                try { target.RequireActive(); work(); }
                catch (Exception ex) { succeeded = false; ctx.Warnings.Add($"after commit (save / plot) FAILED: {ex.GetType().Name}: {ex.Message}"); }
                finally
                {
                    try { if (HostApplicationServices.WorkingDatabase != doc.Database) HostApplicationServices.WorkingDatabase = doc.Database; }
                    catch { /* nothing better to do */ }
                }
            }
        }
        catch (Exception ex)
        {
            succeeded = false;
            ctx.Warnings.Add($"after commit (save / plot) could not start: {ErrorText(ex)}");
        }
        return succeeded;
    }
}

namespace C3dMcpBridge;

/// <summary>
/// Gravity network parts in bulk: reference surface / alignment, design rules re-applied, description - for chosen
/// pipes and structures or all of a network's parts in one operation.
/// </summary>
internal static class NetworkBulkOps
{
    public static void Register(Dictionary<string, Func<EditContext, JsonElement, object>> ops)
    {
        ops["parts_set"] = PartsSet;
    }

    /// <summary>
    /// 'pipes' / 'structures': "all", or a list of names / handles. Neither given: every pipe and structure of the network.
    /// </summary>
    internal static List<CivilDb.Part> ChooseParts(EditContext c, CivilDb.Network net, JsonElement p, string op, OpenMode mode)
    {
        var result = new List<CivilDb.Part>();
        bool givenPipes = Has(p, "pipes"), givenStructures = Has(p, "structures");
        void Take(string key, bool pipe)
        {
            var all = (pipe ? net.GetPipeIds() : net.GetStructureIds()).Cast<ObjectId>().ToList();
            if (!Has(p, key) && (givenPipes || givenStructures)) return;
            if (!Has(p, key) || (p.GetProperty(key).ValueKind == JsonValueKind.String && SameName(p.GetProperty(key).GetString(), "all")))
            {
                result.AddRange(all.Select(id => (CivilDb.Part)c.Tr.GetObject(id, mode)));
                return;
            }
            var own = new HashSet<ObjectId>(all);
            foreach (var text in StrList(p, key, 20000))
            {
                var id = NetworkEditOps.PartId(c.Tr, c.Db, c.Civ, text, net.Name, pipe, op);
                if (!own.Contains(id)) throw new ArgumentException($"{op}: '{text}' is not a {(pipe ? "pipe" : "structure")} of network '{net.Name}'.");
                result.Add((CivilDb.Part)c.Tr.GetObject(id, mode));
            }
        }
        Take("pipes", true);
        Take("structures", false);
        return result.GroupBy(x => x.ObjectId).Select(g => g.First()).ToList();
    }

    private static object PartsSet(EditContext c, JsonElement p)
    {
        const string op = "parts_set";
        var net = FindPipeNetwork(c.Civ, c.Tr, NeedStr(p, "network"));
        var parts = ChooseParts(c, net, p, op, OpenMode.ForWrite);
        if (parts.Count == 0) throw new ArgumentException($"{op}: no parts chosen in network '{net.Name}'.");
        ObjectId surf = StrParam(p, "reference_surface") is { Length: > 0 } sn ? FindSurface(c.Civ, c.Tr, sn).ObjectId : ObjectId.Null;
        ObjectId align = StrParam(p, "reference_alignment") is { Length: > 0 } an ? FindAlignment(c.Civ, c.Tr, an).ObjectId : ObjectId.Null;
        string? desc = StrParam(p, "description");
        bool rules = BoolParam(p, "apply_rules") == true;
        if (surf.IsNull && align.IsNull && desc == null && !rules)
            throw new ArgumentException($"{op}: give reference_surface, reference_alignment, description and / or apply_rules: true.");
        var done = new Dictionary<string, int>();
        var rulesFailed = new List<string>();
        void Count(string k) => done[k] = done.TryGetValue(k, out int n) ? n + 1 : 1;
        foreach (var part in parts)
        {
            if (!surf.IsNull) { part.RefSurfaceId = surf; Count("referenceSurface"); }
            if (!align.IsNull) { part.RefAlignmentId = align; Count("referenceAlignment"); }
            if (desc != null) { part.Description = desc; Count("description"); }
        }
        // Rules last, so they see the new reference surface (cover rules, rim to surface).
        if (rules)
            foreach (var part in parts)
            {
                bool ok;
                try { ok = part.ApplyRules(); } catch (Exception ex) { ok = false; c.Warn($"{part.Name}: rules not applied: {ex.Message}"); }
                if (ok) Count("rulesApplied"); else if (rulesFailed.Count < 100) rulesFailed.Add(part.Name);
            }
        return new
        {
            network = net.Name, parts = parts.Count,
            pipes = parts.Count(x => x is CivilDb.Pipe), structures = parts.Count(x => x is CivilDb.Structure),
            done, rulesNotApplied = rulesFailed.Count > 0 ? rulesFailed : null,
        };
    }
}

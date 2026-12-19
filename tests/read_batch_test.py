"""Offline test of read_batch (0.33): reads run in order with the batch target, errors stay in place, edits are refused."""
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1] / "server"))
import server  # noqa: E402

calls = []


def fake(name, params, timeout=None):
    calls.append((name, dict(params)))
    if name == "list_surfaces":
        raise RuntimeError("no drawing")
    return {"read": name}


server.call = fake
out = server._dispatch("read_batch", {"reads": [{"action": "get_drawing_info"}, {"action": "list_surfaces"},
                                                {"action": "list_alignments", "params": {"target": "OWN"}}],
                                      "target": "T1"}, True, False)
assert out["count"] == 3 and out["failed"] == 1, out
assert [r["ok"] for r in out["results"]] == [True, False, True], out
assert calls == [("get_drawing_info", {"target": "T1"}), ("list_surfaces", {"target": "T1"}),
                 ("list_alignments", {"target": "OWN"})], calls
calls.clear()
out = server._dispatch("read_batch", {"reads": [{"action": "list_surfaces"}, {"action": "list_alignments"}],
                                      "stop_on_error": True}, True, False)
assert out["count"] == 1 and len(calls) == 1, out
for bad in ({"reads": [{"action": "edit"}]}, {"reads": [{"action": "view_snapshot"}]}, {"reads": [{"action": "read_batch"}]},
            {"reads": [{"action": "qa_checks"}]}, {"reads": []}, {"reads": [{"action": "list_surfaces", "x": 1}]},
            {"reads": [{"action": "list_surfaces"}] * 21}, {"reads": [{"action": "list_surfaces"}], "stop_on_error": "yes"}):
    try:
        server._dispatch("read_batch", bad, True, False)
    except ValueError:
        continue
    raise AssertionError(f"not refused: {bad}")
# A read-only tool may batch; a parameter a read does not know is reported in place, not sent.
out = server._dispatch("read_batch", {"reads": [{"action": "list_surfaces", "params": {"colour": 1}}]}, True, False)
assert out["failed"] == 1 and "unknown parameter" in out["results"][0]["error"], out
print("read_batch ok")

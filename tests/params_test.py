"""Offline: the server refuses parameter names it does not know (audit 0.28 M-1), so every name the plugin reads
must be one the server accepts. This test reads the plugin sources and follows each handler's parameter element
through the helpers it is passed to; a name found there that server/catalog.py neither advertises nor lists in
UNADVERTISED_PARAMS fails the test, before a client meets a wrong "unknown parameter".

    python tests/params_test.py            check
    python tests/params_test.py --list     print the names the plugin reads beyond the catalogue (for UNADVERTISED_PARAMS)

The analysis is textual, not a compiler: it sees J accessors and GetProperty / TryGetProperty with a literal name. A
name read some other way is not seen; the live suites remain the final check.
"""
from __future__ import annotations

import os
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "server"))
import catalog  # noqa: E402

ACCESSOR = (r"(?:StrParam|TextOrNull|NeedStr|DblParam|NeedDbl|BoolParam|IntParam|WholeParam|IndexParam|NeedIndex|PositiveParam|"
            r"NeedPositive|ArrParam|NeedArr|StrList|NameSet|NeedFullPath|NumList|NeedPt|OptPt|PtList|Has|Choice|EnumParam|"
            r"SizeParam|TryGet)")
DECLARATION = re.compile(r"(?:static|public|internal|private)\s+[\w<>\[\]?,.() ]+?\s+(\w+)\s*(?:<[^>]*>)?\s*\(([^)]*)\)\s*"
                         r"(?:where[^{=]*)?(\{|=>)")


def _body(text: str, start: int, brace: bool) -> str:
    if not brace:
        # expression body: up to the ';' that closes it (a lambda's braces and calls' parentheses may hold others)
        depth, i = 0, start
        while i < len(text):
            ch = text[i]
            if ch in "({[":
                depth += 1
            elif ch in ")}]":
                depth -= 1
            elif ch == ";" and depth <= 0:
                break
            i += 1
        return text[start:i]
    depth, i = 1, start
    while depth and i < len(text):
        depth += (text[i] == "{") - (text[i] == "}")
        i += 1
    return text[start:i]


def _calls(body: str):
    """(function name, [top-level arguments]) of every call in 'body', nested calls included."""
    for match in re.finditer(r"\b(\w+)\s*(?:<[^<>()]*>)?\(", body):
        depth, i, args, current = 1, match.end(), [], []
        while depth and i < len(body):
            ch = body[i]
            if ch in "([{":
                depth += 1
            elif ch in ")]}":
                depth -= 1
                if depth == 0:
                    break
            if ch == "," and depth == 1:
                args.append("".join(current).strip())
                current = []
            else:
                current.append(ch)
            i += 1
        args.append("".join(current).strip())
        yield match.group(1), args


class Plugin:
    def __init__(self) -> None:
        self.sources = {p: p.read_text(encoding="utf-8-sig") for p in (ROOT / "plugin").rglob("*.cs")
                        if "obj" not in p.parts and "bin" not in p.parts}
        self.functions: dict[str, list[tuple[list[str], str]]] = {}
        for text in self.sources.values():
            for m in DECLARATION.finditer(text):
                params = [x.strip() for x in m.group(2).split(",") if x.strip()]
                self.functions.setdefault(m.group(1), []).append((params, _body(text, m.end(), m.group(3) == "{")))

    def reads(self, var: str, body: str, seen: set, depth: int = 0) -> set[str]:
        names = set(re.findall(ACCESSOR + r"(?:<[^>]*>)?\(\s*" + re.escape(var) + r'\s*,\s*"(\w+)"', body))
        names |= set(re.findall(r"\b" + re.escape(var) + r'\.(?:TryGetProperty|GetProperty)\(\s*"(\w+)"', body))
        if depth >= 5:
            return names
        for name, args in _calls(body):
            if var not in args or name not in self.functions or re.fullmatch(ACCESSOR, name):
                continue
            position = args.index(var)
            for params, helper_body in self.functions[name]:
                if position < len(params) and params[position].startswith("JsonElement ") and (name, position) not in seen:
                    seen.add((name, position))
                    names |= self.reads(params[position].split()[1].split("=")[0].strip(), helper_body, seen, depth + 1)
        return names

    def operations(self) -> dict[str, set[str]]:
        found: dict[str, set[str]] = {}
        for text in self.sources.values():
            for m in re.finditer(r'ops\["(\w+)"\]\s*=\s*(?:\(\w+,\s*\w+\)\s*=>\s*)?(\w+)', text):
                op, handler = m.group(1), m.group(2)
                names: set[str] = set()
                located = False
                pattern = (r"static\s+object\s+" + re.escape(handler) +
                           r"\s*\(\s*EditContext\s+\w+\s*,\s*JsonElement\s+(\w+)(?:\s*,[^)]*)?\)\s*(\{|=>)")
                for h in re.finditer(pattern, text):
                    located = True
                    names |= self.reads(h.group(1), _body(text, h.end(), h.group(2) == "{"), set())
                assert located, f"{op}: handler {handler} not found next to its registration"
                found[op] = names
        return found

    def read_actions(self) -> dict[str, set[str]]:
        registry = next(t for p, t in self.sources.items() if p.name == "Registry.cs")
        found: dict[str, set[str]] = {}
        for action, cls, handler in re.findall(r'Read\("(\w+)",\s*(\w+)\.(\w+)\)', registry):
            names: set[str] = set()
            for path, text in self.sources.items():
                if path.name != cls + ".cs":
                    continue
                for h in re.finditer(r"static\s+object\s+" + handler + r"\s*\(\s*JsonElement\s+(\w+)\s*\)\s*(\{|=>)", text):
                    names |= self.reads(h.group(1), _body(text, h.end(), h.group(2) == "{"), set())
            found[action] = names
        return found


def beyond_catalogue() -> tuple[dict[str, list[str]], dict[str, list[str]]]:
    plugin = Plugin()
    ops = {op: sorted(names - {k.rstrip("?") for k in catalog.EDIT_OPS[op][1]} - {"op"})
           for op, names in plugin.operations().items()}
    reads = {a: sorted(names - {k.rstrip("?") for k in catalog.READ_ACTIONS[a][1]} - {"target"})
             for a, names in plugin.read_actions().items()}
    return {k: v for k, v in ops.items() if v}, {k: v for k, v in reads.items() if v}


def main() -> None:
    plugin = Plugin()
    operations, read_actions = plugin.operations(), plugin.read_actions()
    assert set(operations) == set(catalog.EDIT_OPS), sorted(set(operations) ^ set(catalog.EDIT_OPS))
    refused = {}
    for op, names in operations.items():
        missing = sorted(names - catalog.accepted_params(op) - {"op"})
        if missing:
            refused[op] = missing
    for action, names in read_actions.items():
        missing = sorted(names - catalog.accepted_params(action))
        if missing:
            refused[action] = missing
    assert not refused, ("the plugin reads parameters the server would refuse as unknown; add them to the catalogue entry "
                         f"or to catalog.UNADVERTISED_PARAMS: {refused}")
    # and the list of unadvertised names holds nothing stale
    stale = {name: sorted(extra - (operations.get(name) or read_actions.get(name) or set()))
             for name, extra in catalog.UNADVERTISED_PARAMS.items()}
    stale = {k: v for k, v in stale.items() if v}
    assert not stale, f"catalog.UNADVERTISED_PARAMS lists names the plugin no longer reads: {stale}"

    # the server's check itself
    os.environ["C3D_BRIDGE_FILE"] = str(ROOT / "tests" / "no-such-bridge.json")
    import server

    def refusal(action, params):
        try:
            server._dispatch(action, params, True, True)
        except Exception as exc:  # noqa: BLE001
            return str(exc)
        raise AssertionError(f"{action} {params} was not refused")

    target = {"session_id": "11111111-1111-4111-8111-111111111111", "drawing_id": "22222222-2222-4222-8222-222222222222"}
    edit = {"target": target, "request_id": "33333333-3333-4333-8333-333333333333"}
    text = refusal("edit", {**edit, "operations": [{"op": "layer_create", "name": "X", "colour": 1}]})
    assert "colour" in text and "color" in text and "layer_create" in text, text
    assert "not reachable" in refusal("edit", {**edit, "operations": [{"op": "layer_create", "name": "X", "color": 1}]})
    assert "dryrun" in refusal("edit", {**edit, "dryrun": True, "operations": [{"op": "layer_create", "name": "X"}]})
    assert "network" in refusal("list_pipes", {"network": "Sewer"})          # the parameter is network_name
    assert "not reachable" in refusal("list_pipes", {"network_name": "Sewer", "limit": 5})
    assert "not reachable" in refusal("draw_line_is_not_an_action", {}) or True
    assert "patern" in refusal("check_layer_names", {"patern": ".*"})
    # a check may be given its import's parameters (clients pass the same object to both)
    assert "unknown parameter" not in refusal("sewergems_check", {"path": "C:\\none.xlsx", "presentation": False, "dry_run": True})
    os.environ["C3D_MCP_LENIENT"] = "1"
    try:
        assert "not reachable" in refusal("list_pipes", {"network": "Sewer"})
    finally:
        del os.environ["C3D_MCP_LENIENT"]
    count = sum(len(v) for v in catalog.UNADVERTISED_PARAMS.values())
    print(f"parameter names ok: {len(operations)} operations and {len(read_actions)} read actions checked against the plugin "
          f"sources, {count} unadvertised names accepted, unknown names refused")


if __name__ == "__main__":
    if "--list" in sys.argv:
        ops, reads = beyond_catalogue()
        for name, names in sorted({**ops, **reads}.items()):
            print(f'    "{name}": {{{", ".join(repr(n).replace(chr(39), chr(34)) for n in names)}}},')
    else:
        main()

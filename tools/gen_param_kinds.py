"""Writes server/param_kinds.py: for every read action and edit operation, the kind of value the plugin reads for each
parameter (text, number, true or false, a point, one of a fixed set of words ...), taken from the accessor the handler
calls in plugin/**/*.cs. server/catalog.py uses it to fill the parameter descriptions the catalogue leaves empty, so
help(topic) never returns a parameter without at least its format (the tool description is an index since 0.28.2 and
help is the only place a client learns a parameter).

    python tools/gen_param_kinds.py            rewrite the file
    python tools/gen_param_kinds.py --check    exit 1 if the file is out of date (used by tests/smoke_test.py)

The analysis is textual (see tests/params_test.py): a parameter read in a way it does not recognise gets no kind and
keeps its empty description.
"""
from __future__ import annotations

import json
import re
import sys
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
sys.path.insert(0, str(ROOT / "tests"))
sys.path.insert(0, str(ROOT / "server"))
from params_test import ACCESSOR, Plugin, _body, _calls  # noqa: E402

TARGET = ROOT / "server" / "param_kinds.py"

KIND = {
    "StrParam": "text", "NeedStr": "text", "TextOrNull": "text",
    "SizeParam": "number or text",
    "DblParam": "number", "NeedDbl": "number", "PositiveParam": "number above 0", "NeedPositive": "number above 0",
    "BoolParam": "true or false",
    "IntParam": "whole number", "WholeParam": "whole number", "IndexParam": "whole number, 0 or more",
    "NeedIndex": "whole number, 0 or more",
    "ArrParam": "list", "NeedArr": "list", "StrList": "list of text", "NameSet": "list of text", "NumList": "list of numbers",
    "NeedFullPath": "full path of a file",
    "NeedPt": "[x, y] or [x, y, z]", "OptPt": "[x, y] or [x, y, z]", "PtList": "list of points [[x, y] or [x, y, z], ...]",
}
# A more specific kind replaces a general one read for the same name (PtList calls NeedArr; a Choice is text).
GENERAL = {"list": ("list of text", "list of numbers", "list of points [[x, y] or [x, y, z], ...]"),
           "text": ("one of", "name of", "handle of")}
# A text parameter handed to one of these look-ups is the name of an object that must exist.
RESOLVER = {
    "FindAlignment": "alignment", "FindProfile": "profile of that alignment", "FindProfileView": "profile view",
    "TryFindSampleLineGroup": "sample line group of that alignment", "FindSurface": "surface", "FindTinForWrite": "TIN surface",
    "FindPipeNetwork": "gravity pipe network", "FindPressureNetwork": "pressure network", "FindCorridor": "corridor",
    "FindAssembly": "assembly",
}
LAYER = "name of an existing layer (default: the current layer)"
HANDLE = "handle of an object: hexadecimal text such as '71B7', from a read action"
TEXT_READ = r"(?:StrParam|NeedStr)"


def _literal(arg: str) -> str | None:
    match = re.fullmatch(r'"([^"\\]*)"', arg.strip())
    return match.group(1) if match else None


class Kinds(Plugin):
    def kinds(self, var: str, body: str, seen: set, depth: int = 0) -> dict[str, set[str]]:
        found: dict[str, set[str]] = {}

        def add(name: str, kind: str) -> None:
            found.setdefault(name, set()).add(kind)

        for call, args in _calls(body):
            if len(args) < 2 or args[0] != var:
                continue
            name = _literal(args[1])
            if name is None:
                continue
            if call == "Choice":
                allowed = [_literal(a) for a in args[3:]]
                default = _literal(args[2]) if len(args) > 2 else None
                if allowed and all(a is not None for a in allowed):
                    add(name, "one of: " + " | ".join(allowed) + (f" (default {default})" if default else ""))
                else:
                    add(name, "text")
            elif call == "EnumParam":
                default = args[2].strip() if len(args) > 2 else ""
                enum = default.rsplit(".", 1)
                add(name, f"text: a {enum[0].split('.')[-1]} value (default {enum[1]})" if len(enum) == 2 and enum[1].isidentifier()
                    else "text")
            elif call in ("IntParam", "WholeParam") and len(args) >= 5 and re.fullmatch(r"-?\d+", args[2].strip()) \
                    and re.fullmatch(r"-?\d+", args[3].strip()) and re.fullmatch(r"-?\d+", args[4].strip()):
                add(name, f"whole number {args[3].strip()} to {args[4].strip()} (default {args[2].strip()})")
            elif call in KIND:
                add(name, KIND[call])
        # names of existing objects: the text read is handed to a look-up, directly or through a local variable
        held = {m.group(1): m.group(2) for m in re.finditer(
            r"\b(\w+)\s*=\s*" + TEXT_READ + r"\(\s*" + re.escape(var) + r'\s*,\s*"(\w+)"\s*\)\s*;', body)}
        for call, args in _calls(body):
            noun = RESOLVER.get(call)
            if call == "Layer" and args == [var]:
                add("layer", LAYER)
            style = _literal(args[-1]) if call == "Id" and len(args) == 3 else None      # Styles.Id(collection, name, what)
            if call in ("LayerId", "IdFromHandle") or noun or style:
                for arg in args:
                    direct = re.fullmatch(TEXT_READ + r"\(\s*" + re.escape(var) + r'\s*,\s*"(\w+)"\s*\)', arg)
                    name = direct.group(1) if direct else held.get(arg)
                    if name:
                        add(name, LAYER if call == "LayerId" else HANDLE if call == "IdFromHandle"
                            else f"name of an existing {style} (default: 'Standard', else the first; see list_styles)" if style
                            else f"name of an existing {noun}")
        if depth >= 5:
            return found
        for call, args in _calls(body):
            if var not in args or call not in self.functions or re.fullmatch(ACCESSOR, call):
                continue
            position = args.index(var)
            for params, helper_body in self.functions[call]:
                if position < len(params) and params[position].startswith("JsonElement ") and (call, position) not in seen:
                    seen.add((call, position))
                    inner = self.kinds(params[position].split()[1].split("=")[0].strip(), helper_body, seen, depth + 1)
                    for name, kinds in inner.items():
                        found.setdefault(name, set()).update(kinds)
        return found

    def operation_kinds(self) -> dict[str, dict[str, set[str]]]:
        out: dict[str, dict[str, set[str]]] = {}
        for text in self.sources.values():
            for m in re.finditer(r'ops\["(\w+)"\]\s*=\s*(?:\(\w+,\s*\w+\)\s*=>\s*)?(\w+)', text):
                pattern = (r"static\s+object\s+" + re.escape(m.group(2)) +
                           r"\s*\(\s*EditContext\s+\w+\s*,\s*JsonElement\s+(\w+)(?:\s*,[^)]*)?\)\s*(\{|=>)")
                for h in re.finditer(pattern, text):
                    for name, kinds in self.kinds(h.group(1), _body(text, h.end(), h.group(2) == "{"), set()).items():
                        out.setdefault(m.group(1), {}).setdefault(name, set()).update(kinds)
        return out

    def read_kinds(self) -> dict[str, dict[str, set[str]]]:
        registry = next(t for p, t in self.sources.items() if p.name == "Registry.cs")
        out: dict[str, dict[str, set[str]]] = {}
        for action, cls, handler in re.findall(r'Read\("(\w+)",\s*(\w+)\.(\w+)\)', registry):
            for path, text in self.sources.items():
                if path.name != cls + ".cs":
                    continue
                for h in re.finditer(r"static\s+object\s+" + handler + r"\s*\(\s*JsonElement\s+(\w+)\s*\)\s*(\{|=>)", text):
                    for name, kinds in self.kinds(h.group(1), _body(text, h.end(), h.group(2) == "{"), set()).items():
                        out.setdefault(action, {}).setdefault(name, set()).update(kinds)
        return out


def _one(kinds: set[str]) -> str | None:
    """One description from the kinds read for a name; None when they disagree (the name is read in two ways)."""
    kinds = set(kinds)
    for general, specific in GENERAL.items():
        if general in kinds and any(k.startswith(specific) for k in kinds - {general}):
            kinds.discard(general)
    if "whole number" in kinds and any(k.startswith("whole number ") or k.startswith("whole number,") for k in kinds):
        kinds.discard("whole number")
    if "number" in kinds and "number or text" in kinds:
        kinds.discard("number or text")
    prefix = "name of an existing "
    if len(kinds) > 1 and all(k.startswith(prefix) for k in kinds):
        # the same parameter names one of several kinds of object, e.g. a gravity or a pressure network
        tails = {k[len(prefix):].partition(" (default")[1:] for k in kinds}
        if len(tails) == 1:
            nouns = sorted(k[len(prefix):].partition(" (default")[0] for k in kinds)
            return prefix + " or ".join(nouns) + "".join(next(iter(tails)))
    return next(iter(kinds)) if len(kinds) == 1 else None


def table() -> dict[str, dict[str, str]]:
    plugin = Kinds()
    merged = {**plugin.read_kinds(), **plugin.operation_kinds()}
    out: dict[str, dict[str, str]] = {}
    for entry in sorted(merged):
        row = {name: kind for name in sorted(merged[entry]) if (kind := _one(merged[entry][name]))}
        if row:
            out[entry] = row
    return out


def render() -> str:
    lines = ['"""Generated by tools/gen_param_kinds.py from the plugin sources - do not edit by hand.',
             "",
             "For each read action and edit operation: the kind of value the plugin reads for a parameter. server/catalog.py",
             'fills empty parameter descriptions from it."""',
             "",
             "PARAM_KINDS: dict[str, dict[str, str]] = {"]
    for entry, row in table().items():
        lines.append(f"    {json.dumps(entry)}: {{")
        lines += [f"        {json.dumps(name)}: {json.dumps(kind)}," for name, kind in row.items()]
        lines.append("    },")
    lines.append("}")
    return "\n".join(lines) + "\n"


if __name__ == "__main__":
    text = render()
    if "--check" in sys.argv:
        current = TARGET.read_text(encoding="utf-8") if TARGET.exists() else ""
        if current != text:
            print("server/param_kinds.py is out of date: run python tools/gen_param_kinds.py")
            sys.exit(1)
        print("server/param_kinds.py is current")
    else:
        TARGET.write_text(text, encoding="utf-8", newline="\n")
        print(f"wrote {TARGET}")

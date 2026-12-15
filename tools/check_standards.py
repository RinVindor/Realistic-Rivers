#!/usr/bin/env python3
"""Checks the source tree against standards.md.

    python3 tools/check_standards.py [source root]

Prints every refuse-level finding (exit code 1 if there are any) and a count of
flag-level debt per rule. Run it before every build that will be shared.
"""
import os
import re
import sys
from collections import Counter, defaultdict

ROOT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.join(os.path.dirname(__file__), '..'))
SELF = os.path.abspath(__file__)

# Q1: codegen or warning steering.
Q1 = re.compile(r'#pragma\s+warning|\[MethodImpl\b|\[SuppressMessage\b|\bunsafe\s*[{(]|\bunsafe\s+\w|GC\.(Collect|KeepAlive)\(')
# Q2: IL.
Q2 = re.compile(r'HarmonyTranspiler|\bCodeInstruction\b|\bOpCodes\.|Reflection\.Emit|\bDynamicMethod\b|\bILGenerator\b')
# Q3: decompiler shapes.
NUMBERED = re.compile(r'\b(?:num|flag|text|array|val|obj|list|dictionary|item|entity|player|stack|pos|vec|vec3d|value|result|block|slot)\d+\b')
BARE = re.compile(r'\b(?:var|int|float|double|bool|string|long|object|[A-Z]\w*(?:<[^<>;=]*>)?(?:\[\])?)\s+(num|flag|val|obj|text|array)\s*[=;]')
Q3_OTHER = [
    (re.compile(r'\bIL_[0-9a-fA-F]{4}\b'), 'IL label or comment'),
    (re.compile(r'<>c|k__BackingField|_003C'), 'compiler-generated name'),
    (re.compile(r'!\(\s*[\w.]+\s+is\s+'), '!(x is T), write x is not T'),
    (re.compile(r'^// RECOVERED', re.M), 'decompile header'),
    (re.compile(r'\bdefault\((?:float|int|bool|double|long)\)'), 'default(T) for a number'),
]
# Q10: comments and files.
Q10 = re.compile(r'\bclaude\b|anthropic|\bgpt-?\d|\bopus \d|\bsonnet\b|\bilspy\b|decompil|C:\\\\?Users|/mnt/|/home/\w|'
                 r'[\w.+-]+@[\w-]+\.(?:com|net|org)\b|\bmy call\b', re.I)  # add the owner's first name here
# Q4: string-named reflection (flag).
Q4 = re.compile(r'AccessTools\.(?:Field|Method|Property|PropertyGetter|FieldRefAccess|TypeByName)\(|Traverse\.Create|'
                r'\.Get(?:Field|Method|Property)\(\s*"')
Q14 = re.compile(r'//\s*Q14:')
CONST_STR = re.compile(r'const string (\w+)\s*=\s*"([^"]{4,})"')
HARMONY_ID = re.compile(r'(?:HarmonyId|Harmony\w*Id)\s*=\s*"([^"]+)"')
CHANNEL = re.compile(r'(?:ChannelName|Channel)\s*=\s*"([^"]+)"')


def files(sub, exts):
    base = os.path.join(ROOT, sub)
    for dp, dns, fns in os.walk(base):
        dns[:] = [d for d in dns if d not in ('bin', 'obj', '.git')]
        for fn in fns:
            p = os.path.join(dp, fn)
            if fn.endswith(exts) and os.path.abspath(p) != SELF:
                yield p


def rel(p):
    return os.path.relpath(p, ROOT).replace(os.sep, '/')


refusals = []
flags = Counter()
flag_files = defaultdict(Counter)

cs = {rel(p): open(p, encoding='utf-8-sig').read() for p in files('src', ('.cs',))}

for f, text in cs.items():
    lines = text.split('\n')
    for i, line in enumerate(lines, 1):
        if Q1.search(line):
            refusals.append(('Q1', f, i, line.strip()))
        if Q2.search(line):
            refusals.append(('Q2', f, i, line.strip()))
        for m in NUMBERED.finditer(line):
            refusals.append(('Q3', f, i, 'decompiler local ' + m.group(0)))
        for m in BARE.finditer(line):
            refusals.append(('Q3', f, i, 'decompiler local ' + m.group(1)))
        for rx, what in Q3_OTHER:
            if rx.search(line):
                refusals.append(('Q3', f, i, what))
        if Q4.search(line):
            flags['Q4'] += 1
            flag_files['Q4'][f] += 1
        if Q14.search(line):
            flags['Q14 declared'] += 1

# Q10 over code, assets, generators and docs that ship.
for p in list(files('src', ('.cs',))) + list(files('resources', ('.json',))) + list(files('tools', ('.py', '.js'))):
    f = rel(p)
    for i, line in enumerate(open(p, encoding='utf-8-sig', errors='replace'), 1):
        m = Q10.search(line)
        if m:
            refusals.append(('Q10', f, i, 'contains "' + m.group(0) + '"'))
for name in ('HANDOFF.md', 'AGENTS.md', 'RECOVERY.md'):
    if os.path.exists(os.path.join(ROOT, name)):
        refusals.append(('Q10', name, 0, 'agent process notes must not be in the repository'))

# Q6: Harmony ids and channel names defined once.
for rx, what in ((HARMONY_ID, 'Harmony id'), (CHANNEL, 'network channel')):
    seen = defaultdict(list)
    for f, text in cs.items():
        for m in rx.finditer(text):
            seen[m.group(1)].append(f)
    for value, where in seen.items():
        if len(where) > 1:
            refusals.append(('Q6', ', '.join(where), 0, f'{what} "{value}" defined {len(where)} times'))

# Q6 flag: literals that repeat a named string constant.
consts = defaultdict(list)
for f, text in cs.items():
    for m in CONST_STR.finditer(text):
        consts[m.group(2)].append(f)
for value, defs in consts.items():
    needle = '"' + value + '"'
    for f, text in cs.items():
        n = text.count(needle) - defs.count(f)
        if n > 0:
            flags['Q6 literal repeats a constant'] += n
            flag_files['Q6 literal repeats a constant'][f] += n

# Q11: one indentation style.
for f, text in cs.items():
    if re.search(r'^\t', text, re.M):
        refusals.append(('Q11', f, 0, 'tab indentation (run dotnet format)'))
    if re.search(r'^namespace [\w.]+;', text, re.M):
        refusals.append(('Q11', f, 0, 'file-scoped namespace (use namespace X { })'))

by_rule = Counter(r[0] for r in refusals)
for rule, f, line, what in refusals:
    print(f'REFUSE {rule} {f}{":" + str(line) if line else ""}: {what}')
print()
print('Refusals by rule:', dict(sorted(by_rule.items())) or 'none')
print('Flagged debt:')
for k, v in sorted(flags.items()):
    top = ', '.join(f'{fn} {n}' for fn, n in flag_files[k].most_common(5))
    print(f'  {k}: {v}' + (f'  (most: {top})' if top else ''))
sys.exit(1 if refusals else 0)

#!/usr/bin/env python3
"""Lists the numbers that shape the land and rivers, with what each one does, in TUNING.md.

The list is made from the constants themselves and their doc comments, so it cannot tell a different story from the
code. Run it after changing one; `--check` only says whether TUNING.md is up to date.
"""

import os
import re
import sys

ROOT = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
OUTPUT = os.path.join(ROOT, 'TUNING.md')

PARTS = [
    ('The land', 'src/Landscape', None),
    ('Rivers', 'src/Planner', {
        'BraidedReaches', 'ChannelSettler', 'DeltaPlanner', 'InflowLevels', 'OxbowLakes', 'PlanningGrid', 'PlungePools', 'RiverForms',
        'RiverGorges', 'RiverTilePlanner', 'SharedCourses', 'TileStitcher'}),
    ('Rivers: shapes and sizes', 'src/Core', {'ChannelHeads', 'ChannelShape', 'RiverHydraulics', 'StreamPowerErosion'}),
]

CONSTANT = re.compile(r'^        (?:(?:public|internal|private) )const (?:int|double|float|long) (\w+) = (.+);')
# Those that decide how high and rough the land is come first.
RELIEF_FIRST = ['Relief', 'LandscapeWorld', 'LandscapeSimulation', 'Plates', 'Continents', 'Bedrock']
# Bookkeeping: how much is kept in memory, and how finely searches step. Changing these does not change the land.
BOOKKEEPING = re.compile(r'Capacity|CacheLimit|^Max(?:Patches|Sites|Points)$|Bucket|ChunkSide|^Patch$|^InlandChunk$')


def plain(comment):
    """The doc comment's words without its markup."""
    text = re.sub(r'<see cref="(?:\w:)?(?:[\w.]*\.)?(\w+)(?:\([^"]*\))?"\s*/>', r'`\1`', ' '.join(comment))
    text = re.sub(r'<c>(.*?)</c>', r'`\1`', text)
    text = re.sub(r'<remarks>.*?</remarks>', '', text)
    text = re.sub(r'</?\w+[^>]*>', ' ', text)
    text = text.replace('&lt;', '<').replace('&gt;', '>').replace('&amp;', '&')
    return ' '.join(text.split()).replace('|', '\\|')


def constants(path):
    """Every tuned constant of a file, as (name, value, comment)."""
    comment = []
    with open(path, encoding='utf-8-sig') as source:
        for line in source:
            text = line.strip()
            if text.startswith('///'):
                comment.append(text[3:].strip())
                continue

            found = CONSTANT.match(line.rstrip())
            if found and not BOOKKEEPING.search(found.group(1)):
                yield found.group(1), found.group(2), plain(comment)

            comment = []


def document():
    """The whole of TUNING.md, and the constants that say nothing about themselves."""
    unexplained = []
    lines = [
        '# Numbers that shape the land and rivers',
        '',
        'Made by `python3 tools/list_tuned_numbers.py` from the code; change the code, not this file.',
        '',
        'These numbers are part of what a world is. Changing one changes new land in worlds that already exist, and',
        'leaves steps where it meets the old, so a change needs its own setting in `WorldRiverSettings`, off for worlds',
        'made before it. Lengths are in blocks unless a line says otherwise.',
    ]
    for title, folder, only in PARTS:
        lines += ['', '## ' + title]
        files = sorted(os.listdir(os.path.join(ROOT, folder)))
        files.sort(key=lambda name: RELIEF_FIRST.index(name[:-3]) if name[:-3] in RELIEF_FIRST else len(RELIEF_FIRST))
        for name in files:
            kind = name[:-3]
            if not name.endswith('.cs') or (only is not None and kind not in only):
                continue

            rows = list(constants(os.path.join(ROOT, folder, name)))
            if not rows:
                continue

            lines += ['', '### ' + kind, '', '| Number | Value | What it does |', '| --- | --- | --- |']
            for constant, value, meaning in rows:
                if not meaning:
                    unexplained.append(kind + '.' + constant)

                lines.append('| `{}` | {} | {} |'.format(constant, value, meaning))

    return '\n'.join(lines) + '\n', unexplained


def main():
    text, unexplained = document()
    if unexplained:
        print('No doc comment says what these do: ' + ', '.join(unexplained))
        return 1

    if '--check' in sys.argv[1:]:
        with open(OUTPUT, encoding='utf-8') as current:
            if current.read() != text:
                print('TUNING.md is out of date: run python3 tools/list_tuned_numbers.py')
                return 1

        return 0

    with open(OUTPUT, 'w', encoding='utf-8', newline='\n') as output:
        output.write(text)

    return 0


if __name__ == '__main__':
    sys.exit(main())

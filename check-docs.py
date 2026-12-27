#!/usr/bin/env python3
"""Checks the documents and stops with exit code 1 when something is wrong:
  1. every relative link, picture and #anchor in README.md, CHANGELOG.md, PRIVACY.md, SECURITY.md, ROADMAP.md and
     docs/**/*.md leads to a file or a heading that exists (anchors by the rules of GitHub);
  2. every picture in docs/images is used by at least one of them;
  3. every policy of policy/PatchVice.admx is in a table of docs/REFERENCE.md.
Usage: ./check-docs.py [folder of the repository]"""
import os
import re
import sys
from urllib.parse import unquote

ROOT = os.path.abspath(sys.argv[1] if len(sys.argv) > 1 else os.path.dirname(os.path.abspath(__file__)))
FENCE = re.compile(r'^ {0,9}(`{3,}|~{3,})(.*)$')
HEADING = re.compile(r'^ {0,3}(#{1,6})[ \t]+(.*?)(?:[ \t]+#+)?[ \t]*$')
LINK = re.compile(r'\]\(\s*<?([^)\s>]+)>?(?:\s+"[^"]*")?\s*\)')
HTML = re.compile(r'<(?:a|img)\b[^>]*?\b(?:href|src)="([^"]*)"', re.I)
REF = re.compile(r'^ {0,3}\[[^\]]+\]:\s*(\S+)')
IDS = re.compile(r'<[a-z][^>]*?\b(?:id|name)="([^"]+)"', re.I)


def documents():
    names = ['README.md', 'CHANGELOG.md', 'PRIVACY.md', 'SECURITY.md', 'ROADMAP.md']
    for folder, dirs, files in os.walk(os.path.join(ROOT, 'docs')):
        dirs.sort()
        names += [os.path.relpath(os.path.join(folder, f), ROOT) for f in sorted(files) if f.endswith('.md')]
    return names


def lines(path):
    """The lines outside code blocks, with their numbers."""
    fence = None
    with open(path, encoding='utf-8-sig') as f:
        for number, line in enumerate(f, 1):
            line = line.rstrip('\r\n')
            m = FENCE.match(line)
            if fence:
                if m and m.group(1)[0] == fence[0] and len(m.group(1)) >= len(fence) and not m.group(2).strip():
                    fence = None
                continue
            if m:
                fence = m.group(1)
                continue
            yield number, line


def slug(text):
    """The anchor GitHub makes: the visible text in lower case, without punctuation, each space a hyphen."""
    text = re.sub(r'!?\[([^\]]*)\]\([^)]*\)', r'\1', text)
    text = re.sub(r'<[^>]+>', '', text)
    text = re.sub(r'(\*\*|__|`)', '', text)
    text = re.sub(r'\*', '', text)
    text = re.sub(r'[^\w\- ]', '', text.strip().lower())
    return text.replace(' ', '-')


def anchors(path, cache={}):
    if path not in cache:
        found, count = set(), {}
        for _, line in lines(path):
            found.update(IDS.findall(line))
            m = HEADING.match(line)
            if not m:
                continue
            s = slug(m.group(2))
            n = count.get(s, 0)
            count[s] = n + 1
            found.add(s if n == 0 else '%s-%d' % (s, n))
        cache[path] = found
    return cache[path]


def main():
    bad, used, checked = [], set(), 0
    for name in documents():
        path = os.path.join(ROOT, name)
        if not os.path.isfile(path):
            bad.append('%s is missing' % name)
            continue
        for number, line in lines(path):
            text = re.sub(r'(`+)(?!`).+?(?<!`)\1(?!`)', '', line)
            targets = LINK.findall(text) + HTML.findall(text) + REF.findall(text)
            for target in targets:
                if re.match(r'^(?:[a-z][a-z0-9+.-]*:|//)', target, re.I):
                    continue
                # Pages of the repository on GitHub, not files: ../../actions/...
                if name == 'README.md' and target.startswith('../../actions/'):
                    continue
                checked += 1
                where = '%s:%d: %s' % (name, number, target)
                rel, _, anchor = target.partition('#')
                file = os.path.normpath(os.path.join(os.path.dirname(path), unquote(rel))) if rel else path
                if file != ROOT and not file.startswith(ROOT + os.sep):
                    bad.append(where + ' (outside the repository)')
                    continue
                if not os.path.exists(file):
                    bad.append(where + ' (no such file)')
                    continue
                # Windows does not see a wrong case, GitHub does.
                if os.path.basename(file) not in os.listdir(os.path.dirname(file)):
                    bad.append(where + ' (another case)')
                    continue
                used.add(file)
                if anchor and file.endswith('.md') and unquote(anchor) not in anchors(file):
                    bad.append(where + ' (no such heading)')

    images = os.path.join(ROOT, 'docs', 'images')
    for f in sorted(os.listdir(images)):
        if os.path.join(images, f) not in used:
            bad.append('docs/images/%s: no document uses this picture' % f)

    with open(os.path.join(ROOT, 'policy', 'PatchVice.admx'), encoding='utf-8-sig') as f:
        admx = f.read()
    policies = sorted(set(re.findall(r'<policy\b[^>]*\bname="([^"]+)"', admx)))
    with open(os.path.join(ROOT, 'docs', 'REFERENCE.md'), encoding='utf-8-sig') as f:
        rows = set(re.findall(r'(?m)^\| `([A-Za-z]+)` \|', f.read()))
    for p in policies:
        if p not in rows:
            bad.append('docs/REFERENCE.md: the policy %s has no row' % p)

    for b in bad:
        print('check-docs: ' + b, file=sys.stderr)
    if bad:
        return 1
    print('%d links, the pictures and %d policies in the documents are right.' % (checked, len(policies)))
    return 0


sys.exit(main())

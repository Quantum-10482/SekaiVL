# usage: monodis --implmap <built Managed/Assembly-CSharp.dll> <Managed/CriMw.CriWare.Runtime.dll> ... > implmap.txt
#        python3 check_imports.py implmap.txt [imports.tsv]
# Lists the names the built assemblies import from cri_ware_unity that imports.tsv does not have (they would be missing
# from the library: add a row, then an rs_ function if the players need it) and rows the game no longer imports.
import re, sys
live = set()
for l in open(sys.argv[1]):
    m = re.match(r'\d+:\s+.*?::\w+\(.*\)\s+\d+\s+\((\S+)\s+(\S+)\)\s*$', l.strip())
    if m and m.group(2) == "cri_ware_unity": live.add(m.group(1))
table = sys.argv[2] if len(sys.argv) > 2 else __file__.rsplit("/", 1)[0] + "/imports.tsv"
known = {l.split("\t")[0] for l in open(table) if l.strip() and not l.startswith("#")}
print(len(live), "imported,", len(known), "in imports.tsv")
for n in sorted(live - known): print("new:", n)
for n in sorted(known - live): print("no longer imported:", n)

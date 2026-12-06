#!/usr/bin/env python3
"""Static checks that do not need a compiler: XAML well-formed, every resource key used exists,
fa/en dictionaries have identical keys, Core has no WPF/Shapes using (CS0104 guard), braces balance."""
import re, sys, glob, os, xml.dom.minidom as md
root = os.path.join(os.path.dirname(os.path.abspath(__file__)), "..")
app = os.path.join(root, "src", "PES13Arena.App"); core = os.path.join(root, "src", "PES13Arena.Core")
errs = []
def read(p): return open(p, encoding="utf-8").read()

xamls = glob.glob(app + "/**/*.xaml", recursive=True)
for f in xamls:
    try: md.parse(f)
    except Exception as e: errs.append(f"XAML not well-formed: {f}: {e}")

def keys(p): return set(re.findall(r'x:Key="([^"]+)"', read(p)))
fa, en = keys(app+"/Strings/fa.xaml"), keys(app+"/Strings/en.xaml")
for k in sorted(fa ^ en): errs.append(f"string key only in one language: {k}")
defined = fa | en
for f in glob.glob(app + "/Themes/*.xaml") + [app+"/Styles/Icons.xaml", app+"/Styles/Controls.xaml", app+"/App.xaml"]:
    defined |= keys(f)
dark, light = keys(app+"/Themes/Dark.xaml"), keys(app+"/Themes/Light.xaml")
for k in sorted(dark ^ light): errs.append(f"theme key only in one theme: {k}")
defined |= {"ImgBg", "ImgBgBlur"}

used = set()
for f in xamls:
    used |= set(re.findall(r'\{(?:DynamicResource|StaticResource)\s+([A-Za-z0-9_]+)\}', read(f)))
code = "".join(read(f) for f in glob.glob(app+"/*.cs") + glob.glob(core+"/*.cs"))
used_code = set(re.findall(r'Loc\.(?:Get|Format)\("([A-Za-z0-9_]+)"', code))
used_code |= set(re.findall(r'"((?:Err|Probe|Tr|Log)_[A-Za-z0-9_]+)"', code))
# keys built from enum names
used_code |= {f"Game_{s}" for s in ["NotConfigured","FolderMissing","ExeMissing","ExeInvalid"]}
used_code |= {f"Hosts_{s}" for s in ["Present","Missing","Conflict"]}
used_code |= {f"Step_{s}" for s in ["Check","Download","Verify","Backup","Install","Recheck"]}
used_code |= {f"State_{s}" for s in ["ok","warn","bad","unknown"]}
for k in sorted(k for k in ((used | used_code) - defined) if not k.endswith("_")): errs.append(f"resource key used but not defined: {k}")

for f in glob.glob(core+"/*.cs"):
    t = read(f)
    if "System.Windows" in t: errs.append(f"Core must not reference WPF: {f}")
for f in glob.glob(app+"/*.cs") + glob.glob(app+"/Views/*.cs"):
    t = read(f)
    if "System.Windows.Shapes" in t and re.search(r'\bPath\.', t): errs.append(f"CS0104 risk (Shapes + Path.): {f}")
for f in glob.glob(app+"/**/*.cs", recursive=True) + glob.glob(core+"/*.cs"):
    t = re.sub(r"'(?:\\.|[^'\\])'", "''", read(f))
    t = re.sub(r'@"(?:[^"]|"")*"', '""', t); t = re.sub(r'"(?:\\.|[^"\\])*"', '""', t)
    t = re.sub(r'//.*', '', t); t = re.sub(r'/\*.*?\*/', '', t, flags=re.S)
    for a, b in ("{}", "()", "[]"):
        if t.count(a) != t.count(b): errs.append(f"unbalanced {a}{b} in {f}")

print(f"xaml files: {len(xamls)}  string keys: {len(fa)}  keys used: {len(used|used_code)}")
if errs:
    print("FAIL"); [print(" -", e) for e in errs]; sys.exit(1)
print("PASS: static resource checks")

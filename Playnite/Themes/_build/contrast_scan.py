import re, os, sys, xml.etree.ElementTree as ET
# Usage: python contrast_scan.py <unzipped blue working file> <unzipped Teal or Pink theme>
STD, NEW = sys.argv[1], sys.argv[2]
X = '{http://schemas.microsoft.com/winfx/2006/xaml}'

def hexrgba(h):
    h = h.lstrip('#')
    if len(h) == 6: h = 'FF' + h
    if len(h) == 3: h = 'FF' + ''.join(c*2 for c in h)
    if len(h) == 4: h = ''.join(c*2 for c in h)
    a, r, g, b = (int(h[i:i+2], 16) for i in (0, 2, 4, 6))
    return (r, g, b, a / 255)

NAMED = {'white': '#FFFFFF', 'black': '#000000', 'transparent': '#00000000', 'orangered': '#FF4500', 'red': '#FF0000'}

def resources(root_dir):
    colors, brushes = {}, {}
    for dp, _, fs in os.walk(root_dir):
        for f in fs:
            if not f.endswith('.xaml'): continue
            t = open(os.path.join(dp, f), encoding='utf-8-sig').read()
            for m in re.finditer(r'<Color x:Key="([^"]+)">\s*([^<\s]+)\s*</Color>', t):
                colors[m.group(1)] = m.group(2)
            for m in re.finditer(r'<SolidColorBrush x:Key="([^"]+)"[^>]*Color="([^"]+)"', t):
                brushes[m.group(1)] = m.group(2)
            for m in re.finditer(r'<(Linear|Radial)GradientBrush x:Key="([^"]+)"(.*?)</\1GradientBrush>', t, re.S):
                stops = re.findall(r'Color="([^"]+)"', m.group(3))
                brushes[m.group(2)] = ('grad', stops)
    return colors, brushes

def resolve(val, res, depth=0):
    colors, brushes = res
    if val is None or depth > 6: return None
    val = val.strip()
    m = re.match(r'\{(?:Dynamic|Static)Resource ([^}]+)\}', val)
    if m:
        k = m.group(1).strip()
        if k in brushes:
            b = brushes[k]
            if isinstance(b, tuple):
                cs = [resolve(s, res, depth + 1) for s in b[1]]
                cs = [c for c in cs if c]
                if not cs: return None
                return tuple(sum(c[i] for c in cs) / len(cs) for i in range(4))
            return resolve(b, res, depth + 1)
        if k in colors: return resolve(colors[k], res, depth + 1)
        return None
    if val.lower() in NAMED: val = NAMED[val.lower()]
    if re.match(r'^#[0-9A-Fa-f]{3,8}$', val): return hexrgba(val)
    return None

def over(c, base):
    a = c[3]
    return tuple(c[i] * a + base[i] * (1 - a) for i in range(3))

def lum(c):
    def ch(x):
        x /= 255
        return x / 12.92 if x <= 0.03928 else ((x + 0.055) / 1.055) ** 2.4
    return 0.2126 * ch(c[0]) + 0.7152 * ch(c[1]) + 0.0722 * ch(c[2])

def cr(a, b):
    la, lb = lum(a), lum(b)
    return (max(la, lb) + .05) / (min(la, lb) + .05)

def pairs(path):
    """yield (where, bg_value, fg_value) in document order"""
    t = open(path, encoding='utf-8-sig').read()
    try:
        root = ET.fromstring(t)
    except ET.ParseError:
        return
    out = []
    def walk(el, ctx):
        tag = el.tag.split('}')[-1]
        if tag == 'Style':
            key = el.get(X + 'Key') or el.get('TargetType') or '?'
            base = {}
            for s in el.findall('./{*}Setter'):
                if s.get('Property') in ('Background', 'Foreground') and s.get('Value'):
                    base[s.get('Property')] = s.get('Value')
            if 'Background' in base and 'Foreground' not in base:
                base['Foreground'] = '{DynamicResource TextBrush}'
                key += ' (inherited text)'
            if 'Background' in base and 'Foreground' in base:
                out.append(('Style ' + key, base['Background'], base['Foreground']))
            for trig in el.iter():
                ttag = trig.tag.split('}')[-1]
                if ttag in ('Trigger', 'DataTrigger', 'MultiTrigger', 'MultiDataTrigger'):
                    d = dict(base)
                    changed = False
                    for s in trig.findall('./{*}Setter'):
                        if s.get('Property') in ('Background', 'Foreground') and s.get('Value') and not s.get('TargetName'):
                            d[s.get('Property')] = s.get('Value'); changed = True
                    if changed and 'Background' in d and 'Foreground' in d:
                        cond = trig.get('Property') or trig.get('Binding') or ttag
                        out.append(('Style ' + key + ' [' + str(cond) + '=' + str(trig.get('Value')) + ']', d['Background'], d['Foreground']))
        bg, fg = el.get('Background'), el.get('Foreground')
        if bg and fg and '{TemplateBinding' not in bg + fg:
            out.append((tag + ' ' + (el.get('Name') or el.get(X + 'Name') or ''), bg, fg))
        for c in el:
            walk(c, ctx)
    walk(root, None)
    return out

rs, rp = resources(STD), resources(NEW)
BASE_S, BASE_P = hexrgba('#2c323d'), hexrgba('#23262B')   # typical window colour behind see-through fills
rows = []
blend = []
for dp, _, fs in os.walk(STD):
    for f in fs:
        if not f.endswith('.xaml'): continue
        rel = os.path.relpath(os.path.join(dp, f), STD)
        ps, pp = pairs(os.path.join(STD, rel)), pairs(os.path.join(NEW, rel))
        if not ps or not pp or len(ps) != len(pp): continue
        for (w, bs, fs_), (_, bp, fp) in zip(ps, pp):
            cbs, cfs, cbp, cfp = resolve(bs, rs), resolve(fs_, rs), resolve(bp, rp), resolve(fp, rp)
            if not all([cbs, cfs, cbp, cfp]): continue
            if cbs[3] < 0.05 or cbp[3] < 0.05: continue   # transparent background: depends on what's behind
            bgs, bgp = over(cbs, BASE_S[:3]), over(cbp, BASE_P[:3])
            fgs, fgp = over(cfs, bgs), over(cfp, bgp)
            s, p = cr(bgs, fgs), cr(bgp, fgp)
            if p < 3.0 and p < s * 0.8:
                rows.append((round(p, 2), round(s, 2), rel, w, bp, fp))
            ws, wp = cr(bgs, BASE_S[:3]), cr(bgp, BASE_P[:3])
            if ws >= 1.15 and wp < 1.1:
                blend.append((round(wp, 2), round(ws, 2), rel, w, bp))
rows.sort()
for r in rows:
    print('new %-5s std %-5s | %s | %s | bg=%s fg=%s' % r)
print(len(rows), 'pairs lost contrast')
print()
seen=set()
for r in sorted(blend):
    if (r[2], r[4]) in seen: continue
    seen.add((r[2], r[4]))
    print('blends: new %-5s std %-5s | %s | %s | bg=%s' % r)
print(len(seen), 'backgrounds blend into the window')

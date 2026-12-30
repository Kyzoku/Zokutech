"""Makes a Helium Tweaked color version from the finished blue build, using the Kryzalin Theme palette.

    python recolor_theme.py "Helium Tweaked.pthm" OUTFOLDER Teal Pink
    python recolor_theme.py "Helium Tweaked.pthm" OUTFOLDER --preview Teal Pink Pink:Plum

Each look is Accent or Accent:Base (Graphite, the dark gray, is the default base). --preview gives each one its own
name and Id, so it installs beside the real themes instead of replacing them. Needs only Python and palette.json beside this file.
The blue build stays the source, so layout work in build_theme.py doesn't change. Dark grays keep their order from
dark to light, so none of the after-the-fact fixes the old Pastel recolor needed are necessary.
"""
import json, math, os, re, sys, uuid, zipfile

HERE = os.path.dirname(os.path.abspath(__file__))
PALETTE = json.load(open(os.path.join(HERE, 'palette.json'), encoding='utf-8'))
# Playnite sees a theme by its Id. Teal and Pink keep the Ids of Helium Tweaked and Pastel, so they install as updates.
IDS = {'Teal': 'd16aec2d-1fae-403c-939c-3c731e991b21', 'Pink': '7d2c4e9a-5b31-4c8f-a6e2-f1c3a8b5d790'}

# ---- color math (OKLCH: lightness, strength, hue as the eye sees them)
def rgb(h): return [int(h[i:i + 2], 16) for i in (1, 3, 5)]
def lin(v): return v / 12.92 if v <= .04045 else ((v + .055) / 1.055) ** 2.4
def enc(v): return 12.92 * v if v <= .0031308 else 1.055 * v ** (1 / 2.4) - .055
def lch(h):
    r, g, b = [lin(v / 255) for v in rgb(h)]
    l = (.4122214708 * r + .5363325363 * g + .0514459929 * b) ** (1 / 3)
    m = (.2119034982 * r + .6806995451 * g + .1073969566 * b) ** (1 / 3)
    s = (.0883024619 * r + .2817188376 * g + .6299787005 * b) ** (1 / 3)
    L = .2104542553 * l + .7936177850 * m - .0040720468 * s
    A = 1.9779984951 * l - 2.4285922050 * m + .4505937099 * s
    B = .0259040371 * l + .7827717662 * m - .8086757660 * s
    return L, math.hypot(A, B), math.degrees(math.atan2(B, A)) % 360
def make(L, C, H):
    while True:
        A, B = C * math.cos(math.radians(H)), C * math.sin(math.radians(H))
        l, m, s = [(L + x * A + y * B) ** 3 for x, y in ((.3963377774, .2158037573), (-.1055613458, -.0638541728), (-.0894841775, -1.2914855480))]
        c = [4.0767416621 * l - 3.3077115913 * m + .2309699292 * s, -1.2684380046 * l + 2.6097574011 * m - .3413193965 * s, -.0041960863 * l - .7034186147 * m + 1.7076147010 * s]
        if all(-1e-4 <= v <= 1.0001 for v in c):
            return '#%02X%02X%02X' % tuple(round(255 * enc(min(1, max(0, v)))) for v in c)
        C *= .97

def mapper(accent, base):
    a = next(x for x in PALETTE['accents'] if x['name'] == accent)
    b, status = PALETTE['bases'][base], PALETTE['status']['plum' if base == 'Plum' else 'dark']
    aL, aC, aH = lch(a['accent']); dL, dC, dH = lch(a['deep']); bL, bC, bH = lch(b['back'])
    # Colors that must land on an exact palette value
    exact = {'#1A9FFF': a['accent'], '#1E92FF': a['accent'], '#1E90FF': a['deep'], '#DFE3E6': b['text'],
             '#FF6B6B': status['error'], '#FFA500': '#ECB25C', '#3E4047': b['field'], '#808486': b['dim'], '#000025': '#000000'}
    fills = {'#47BDFE': .05, '#47BFFF': .05, '#3A9EEE': .035, '#399AEC': .035, '#3794EA': .02, '#3287E3': .02, '#3081E0': 0,
             '#2A71D8': -.02, '#235ECF': -.05, '#0056D6': -.05, '#2D73FF': 0, '#3366FF': 0, '#049BC3': .035, '#217BBB': 0, '#2E52B5': -.05}   # buttons and gradients with white on them

    def one(h):
        h = h.upper()
        if h in exact: return exact[h]
        if h in fills: return make(dL + fills[h], dC, dH)
        L, C, H = lch(h)
        if h in ('#000000', '#FFFFFF'): return h
        blue = 190 <= H <= 295
        if blue and C >= .09: return make(min(.9, L), aC * min(1.05, C / .15), aH)          # bright blue: the accent
        if blue and C >= .045 and L < .6: return make(L * .95, min(C, aC * .55), aH)          # muted blue: a muted accent
        if blue and C >= .035 and L >= .6: return make(L, aC * .5, aH)                        # pale blue: a pale accent
        if C >= .09:                                                                          # greens and yellows keep their meaning, softer
            return make(L - .07 if 120 < H < 160 and L < .8 else L, C * .68, H)
        if L < .5: L = L if L <= .19 else .19 + (L - .19) * .74                               # dark gray: down to the base's level
        return make(L, bC * (1 if L < .5 else .45) if base == 'Plum' else min(C, .013), bH)
    return one

HEX = re.compile(r'(?<![&\w])#([0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b')
def recolor_text(text, one):
    def sub(m):
        h = m.group(1); alpha = h[:-6]
        return m.group(0) if alpha == '00' else '#' + alpha.upper() + one('#' + h[-6:])[1:]
    return HEX.sub(sub, text)

def build(source, folder, look, preview=False):
    accent, _, base = look.partition(':'); base = base or 'Graphite'
    name = 'Helium Tweaked (%s)' % accent
    if preview:
        name = 'Helium Tweaked (%s%s Preview)' % (accent, '' if base == 'Graphite' else ' ' + base)
        theme_id = str(uuid.uuid5(uuid.NAMESPACE_DNS, name))
    elif accent in IDS: theme_id = IDS[accent]
    else: raise SystemExit('Add a new Id for %s to IDS first.' % accent)
    one = mapper(accent, base); out = os.path.join(folder, name + '.pthm')
    with zipfile.ZipFile(source) as zin, zipfile.ZipFile(out, 'w', zipfile.ZIP_DEFLATED) as zout:
        for item in zin.infolist():
            data = zin.read(item.filename)
            if item.filename.lower().endswith('.xaml'):
                bom = data.startswith(b'\xef\xbb\xbf')
                data = (b'\xef\xbb\xbf' if bom else b'') + recolor_text(data.decode('utf-8-sig'), one).encode('utf-8')
            elif item.filename == 'theme.yaml':
                t = re.sub(r'(?m)^Id:[^\r\n]*', 'Id: ' + theme_id, data.decode('utf-8-sig'))
                data = re.sub(r'(?m)^Name:[^\r\n]*', 'Name: ' + name, t).encode('utf-8')
            zout.writestr(item, data)
    print('built', out)
    return out

if __name__ == '__main__':
    args = [a for a in sys.argv[1:] if a != '--preview']
    if len(args) < 3: raise SystemExit(__doc__)
    for look in args[2:]: build(args[0], args[1], look, '--preview' in sys.argv)

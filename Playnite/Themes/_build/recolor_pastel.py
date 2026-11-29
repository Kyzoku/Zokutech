import re, colorsys, zipfile, uuid, sys
SRC='/mnt/user-data/outputs/Helium (kkcd fork) 1.71.5 + my tweaks.pthm'
OUT='/mnt/user-data/outputs/Helium Tweaked (Pastel).pthm'
NEW_ID='7d2c4e9a-5b31-4c8f-a6e2-pastel0kryz'.replace('pastel0kryz','f1c3a8b5d790')

BG_HUE = 292/360     # dusty mauve for backgrounds/neutrals
TXT_HUE = 320/360    # faint pink tint for light text

def clamp(x): return max(0.0, min(1.0, x))

def remap(r, g, b):
    h, l, s = colorsys.rgb_to_hls(r/255, g/255, b/255)
    hd = h*360
    if l < 0.025 or l > 0.97:                       # black (shadows, masks) / white: keep
        return None
    if s < 0.18:                                    # neutrals
        if l < 0.5:                                 # backgrounds, panels, borders
            h2, s2, l2 = BG_HUE, 0.16 + s*0.4, 0.20 + l*0.50
        else:                                       # text / light greys
            h2, s2, l2 = TXT_HUE, 0.10 + s*0.3, (0.82 + (l - 0.5)*0.2) if l < 0.8 else max(l, 0.94)
    elif 165 <= hd <= 262:                          # blues / cyans / navies -> pinks & lavenders
        if l < 0.30 or (s < 0.40 and l < 0.50):     # dark navy / muted slate tones act as backgrounds (e.g. list selection)
            h2, s2, l2 = BG_HUE, min(max(s, 0.25), 0.35), 0.20 + l*0.50
        else:
            h2 = (322 + (hd - 213) * 0.55) / 360     # spreads across ~295..350
            s2 = clamp(0.10 + s*0.45)
            l2 = 0.72 + l*0.14
    elif hd > 262 or hd < 10:                       # already purple/pink/red-pink: pastelize
        h2, s2, l2 = h, clamp(s*0.6), l + (0.72 - l)*0.45
    else:                                           # green / yellow / orange / red: keep meaning, soften
        h2, s2, l2 = h, clamp(s*0.75), l + (0.68 - l)*0.35
    r2, g2, b2 = colorsys.hls_to_rgb(h2 % 1.0, clamp(l2), clamp(s2))
    return round(r2*255), round(g2*255), round(b2*255)

pat = re.compile(r'(?<![&\w])#([0-9A-Fa-f]{8}|[0-9A-Fa-f]{6})\b')
changed = 0
def sub(m):
    global changed
    hx = m.group(1)
    a = hx[:2] if len(hx) == 8 else ''
    rgb = hx[-6:]
    if a == '00': return m.group(0)
    res = remap(int(rgb[0:2],16), int(rgb[2:4],16), int(rgb[4:6],16))
    if res is None: return m.group(0)
    changed += 1
    return '#' + a.upper() + '%02X%02X%02X' % res

with zipfile.ZipFile(SRC) as zin, zipfile.ZipFile(OUT, 'w', zipfile.ZIP_DEFLATED) as zout:
    for item in zin.infolist():
        data = zin.read(item.filename)
        if item.filename.lower().endswith('.xaml'):
            bom = data.startswith(b'\xef\xbb\xbf')
            t = data.decode('utf-8-sig')
            t = pat.sub(sub, t)
            data = (b'\xef\xbb\xbf' if bom else b'') + t.encode('utf-8')
        elif item.filename == 'theme.yaml':
            t = data.decode('utf-8-sig')
            t = re.sub(r'(?m)^Id:.*$', 'Id: ' + NEW_ID, t)
            t = re.sub(r'(?m)^Name:.*$', 'Name: Helium Tweaked (Pastel)', t)
            t = re.sub(r'(?m)^Author:.*$', 'Author: darklinkpower, KKCD (pastel edit)', t)
            data = t.encode('utf-8')
        zout.writestr(item, data)
print('colors changed:', changed, '| id:', NEW_ID)

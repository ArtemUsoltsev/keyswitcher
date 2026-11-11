# Ж7: фільтри Блума словоформ з орфографічних словників Hunspell -> src/KeySwitcher/Resources/forms/{en,uk,ru}.bloom
#
# Джерела (у репозиторій не кладуться, лише згенеровані фільтри):
#   uk: Hunspell uk_UA 6.8.6 з https://github.com/brown-uk/dict_uk/releases (MPL 1.1)
#   ru: Hunspell ru_RU О. Лебедєва з https://github.com/LibreOffice/dictionaries/tree/master/ru_RU (BSD-подібна)
#   en: SCOWL hunspell-en_US 2026.02.25 з https://github.com/en-wl/wordlist/releases (MIT-подібна)
# Без --src скрипт завантажує їх сам (~4 МБ) у тимчасову теку.
#
# Запуск: python scripts/build-forms.py [--src тека]   (у теці: uk/uk_UA.{aff,dic}, ru/ru_RU.{aff,dic}, en/en_US.{aff,dic})
#
# Формат фільтра (little-endian): "KSBF", версія 1, k (байт), 2 байти 0, m (uint64, біти), n (uint32, слів), далі m/8 байт.
# Хеш — FNV-1a 64 над UTF-8 нормалізованого слова; h1 — молодші 32 біти, h2 — старші | 1; біт i-ї функції — (h1 + i*h2) mod m.
# Має збігатися з src/KeySwitcher/Core/FormFilter.cs.

import argparse, hashlib, io, math, os, re, struct, sys, tempfile, urllib.request, zipfile

ALPHABETS = {
    'en': 'abcdefghijklmnopqrstuvwxyz',
    'uk': 'абвгґдеєжзиіїйклмнопрстуфхцчшщьюя',
    'ru': 'абвгдеёжзийклмнопрстуфхцчшщъыьэюя',
}
# Частка хибних «так». Набране в чужій розкладці — випадкові рядки, і хибне «так» на них ламає рішення; тому детектор
# приймає «так» лише для рядків, схожих на мову за триграмами (Detector.FormMinScore), і тоді 1 % досить
# (стенд: як точний список). Змінюється --fp en=0.0001,uk=0.01.
FALSE_POSITIVE = {'en': 0.01, 'uk': 0.01, 'ru': 0.01}
MIN_LENGTH = 3

# S-12: версії закріплені (релізи dict_uk і SCOWL, коміт LibreOffice/dictionaries), кожне завантаження звіряється
# з SHA-256 з EXPECTED_HASHES. Закріплено 2026-11-11: з цих джерел скрипт відтворює фільтри в репозиторії байт у байт.
# Щоб перейти на новіші: коміт — `git ls-remote https://github.com/LibreOffice/dictionaries master` →
# LIBREOFFICE_DICT_REF, нові адреси релізів — у SOURCES, значення в EXPECTED_HASHES замінити на None і один раз
# запустити з --trust-on-first-use: скрипт надрукує SHA-256 кожного файла; перевірити й вписати сюди.
# Без записаного хеша завантаження не приймається. З --src (свої файли) нічого не завантажується й не звіряється.
LIBREOFFICE_DICT_REF = 'c0865a85eb67dc377f2cf8e8fe2c4fa9e53f0dcb'  # коміт LibreOffice/dictionaries, 2026-11-11. DevSkim: ignore DS173237 - номер коміту, не секрет
_LO = f'https://raw.githubusercontent.com/LibreOffice/dictionaries/{LIBREOFFICE_DICT_REF}/ru_RU/'

SOURCES = {
    'uk': ('https://github.com/brown-uk/dict_uk/releases/download/v6.8.6/hunspell-uk_UA_6.8.6.zip', 'uk_UA'),
    'ru': ([_LO + 'ru_RU.aff', _LO + 'ru_RU.dic'], 'ru_RU'),
    'en': ('https://github.com/en-wl/wordlist/releases/download/rel-2026.02.25/hunspell-en_US-2026.02.25.zip', 'en_US'),
}

# SHA-256 (64 hex, нижній регістр) кожного завантаження; None — ще не записано.
EXPECTED_HASHES = {
    'hunspell-uk_UA_6.8.6.zip': '043ae50d3a30beda0d4aa67562fdbee576e2f862eb6120357c1e5ae5ed3d5e9e',  # DevSkim: ignore DS173237 - контрольна сума, не секрет
    'ru_RU.aff': '38ce7d4af78e211e9bafe4bf7e3d6a2c420591136cb738ec6648f8fdf6524cd7',  # DevSkim: ignore DS173237 - контрольна сума, не секрет
    'ru_RU.dic': 'f6047416a0204adbecf3a451b874ec8a97ee37e2cbc714466ef04d8dbcc0d6fc',  # DevSkim: ignore DS173237 - контрольна сума, не секрет
    'hunspell-en_US-2026.02.25.zip': 'ac8e73310e951d88c52c2cf2ba54ceaca34f8486a81630ac8a75dc5f931179f9',  # DevSkim: ignore DS173237 - контрольна сума, не секрет
}

TRUST_ON_FIRST_USE = False


def fetch(url):
    # Лише https: urllib уміє й file://, а адреса не повинна вести нікуди, крім закріплених джерел.
    if not url.startswith('https://'):
        sys.exit(f'Завантаження лише через https: {url}')
    req = urllib.request.Request(url, headers={'User-Agent': 'KeySwitcher-build/1.0'})
    # Сканери позначають будь-який urlopen зі змінною адресою; тут схему перевірено рядками вище.
    data = urllib.request.urlopen(req, timeout=120).read()  # nosec B310  # nosemgrep: python.lang.security.audit.dynamic-urllib-use-detected.dynamic-urllib-use-detected
    name = url.rsplit('/', 1)[1]
    actual = hashlib.sha256(data).hexdigest()
    expected = EXPECTED_HASHES.get(name)
    if expected:
        if actual != expected.lower():
            sys.exit(f'SHA-256 {name} не збігається: очікувано {expected}, отримано {actual}')
    elif TRUST_ON_FIRST_USE:
        print(f'УВАГА: SHA-256 {name} не задано; отримано {actual} — перевірте й впишіть у EXPECTED_HASHES', file=sys.stderr)
    else:
        sys.exit(f'SHA-256 для {name} не задано в EXPECTED_HASHES (див. коментар у скрипті) — завантаження не прийнято')
    return data


def check_pinned():
    if not re.fullmatch(r'[0-9a-f]{40}', LIBREOFFICE_DICT_REF) and not TRUST_ON_FIRST_USE:
        sys.exit('LIBREOFFICE_DICT_REF не закріплено комітом (див. коментар у скрипті); або --trust-on-first-use')


def download(root):
    for lang, (url, name) in SOURCES.items():
        d = os.path.join(root, lang)
        os.makedirs(d, exist_ok=True)
        if isinstance(url, list):
            for u in url:
                open(os.path.join(d, u.rsplit('/', 1)[1]), 'wb').write(fetch(u))
        else:
            zipfile.ZipFile(io.BytesIO(fetch(url))).extractall(d)


def unmunch(aff, dic):
    """Словоформи: основа і суфікси/префікси одного рівня (як у цих трьох словниках), однолітерні прапорці."""
    rules, cross = {}, {}
    for line in io.open(aff, encoding='utf-8', errors='replace'):
        p = line.split()
        if len(p) >= 4 and p[0] in ('SFX', 'PFX'):
            if len(p) == 4 and p[3].isdigit():
                cross[(p[0], p[1])] = p[2] == 'Y'
                continue
            kind, flag, strip, add = p[0], p[1], p[2], p[3]
            cond = p[4] if len(p) > 4 else '.'
            strip = '' if strip == '0' else strip
            add = '' if add == '0' else add.split('/')[0]
            rx = re.compile((cond + '$') if kind == 'SFX' else ('^' + cond))
            rules.setdefault(flag, []).append((kind, strip, add, rx))
    words = set()
    for line in io.open(dic, encoding='utf-8', errors='replace').read().split('\n')[1:]:
        line = line.strip().split('\t')[0].split(' ')[0]
        if not line:
            continue
        if line.startswith('+') and '=' in line:
            line = line.split('=', 1)[1]
        w, flags = (line.split('/', 1) + [''])[:2]
        if not w:
            continue
        words.add(w)
        sfx, pfx = [], []
        for f in flags:
            for kind, strip, add, rx in rules.get(f, []):
                if kind == 'SFX' and rx.search(w) and w.endswith(strip):
                    sfx.append((f, (w[:len(w) - len(strip)] if strip else w) + add))
                elif kind == 'PFX' and rx.search(w) and w.startswith(strip):
                    pfx.append((f, add + w[len(strip):]))
        words.update(x for _, x in sfx)
        for f, x in pfx:
            words.add(x)
            for f2, s in sfx:
                if cross.get(('PFX', f)) and cross.get(('SFX', f2)):
                    for kind, strip, add, rx in rules.get(f, []):
                        if kind == 'PFX' and rx.search(s) and s.startswith(strip):
                            words.add(add + s[len(strip):])
    return words


def normalize(word, alphabet):
    w = word.lower().replace('’', "'").replace('ʼ', "'").replace('́', '')
    if len(w) < MIN_LENGTH or w[0] not in alphabet or w[-1] not in alphabet:
        return None
    if any(ch not in alphabet and ch not in "'-" for ch in w):
        return None
    return w


def fnv(data):
    h = 0xcbf29ce484222325
    for b in data:
        h ^= b
        h = (h * 0x100000001b3) & 0xFFFFFFFFFFFFFFFF
    return h


def bloom(words, fp):
    n = len(words)
    m = int(math.ceil(-n * math.log(fp) / (math.log(2) ** 2)))
    m = (m + 63) // 64 * 64
    k = max(1, round(m / n * math.log(2)))
    bits = bytearray(m // 8)
    for w in words:
        h = fnv(w.encode('utf-8'))
        h1, h2 = h & 0xFFFFFFFF, (h >> 32) | 1
        for i in range(k):
            idx = (h1 + i * h2) % m
            bits[idx >> 3] |= 1 << (idx & 7)
    return struct.pack('<4sBBHQI', b'KSBF', 1, k, 0, m, n) + bytes(bits), k, m


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--src')
    ap.add_argument('--fp', help='частка хибних «так» за мовами, напр. en=0.00001,uk=0.01')
    ap.add_argument('--only', help='лише ці мови через кому')
    ap.add_argument('--trust-on-first-use', action='store_true',
                    help='прийняти завантаження без записаних хешів і надрукувати їх (див. EXPECTED_HASHES)')
    args = ap.parse_args()
    global TRUST_ON_FIRST_USE
    TRUST_ON_FIRST_USE = args.trust_on_first_use
    for item in (args.fp or '').split(','):
        if item:
            lang, value = item.split('=')
            FALSE_POSITIVE[lang] = float(value)
    root = os.path.dirname(os.path.dirname(os.path.abspath(__file__)))
    out = os.path.join(root, 'src', 'KeySwitcher', 'Resources', 'forms')
    os.makedirs(out, exist_ok=True)
    src = args.src
    if not src:
        check_pinned()
        src = tempfile.mkdtemp(prefix='KeySwitcher-forms-')
        download(src)
    for lang, (_, name) in SOURCES.items():
        if args.only and lang not in args.only.split(','):
            continue
        d = os.path.join(src, lang)
        forms = unmunch(os.path.join(d, name + '.aff'), os.path.join(d, name + '.dic'))
        words = sorted({w for w in (normalize(f, ALPHABETS[lang]) for f in forms) if w})
        data, k, m = bloom(words, FALSE_POSITIVE[lang])
        open(os.path.join(out, lang + '.bloom'), 'wb').write(data)
        print(f'{lang}: словоформ {len(words)}, k={k}, {len(data) / 1e6:.2f} МБ')


if __name__ == '__main__':
    main()

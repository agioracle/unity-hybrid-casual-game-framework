"""Apply PlatformBuildMenu's Unity 2022.3 profile to a staged PlayerSettings asset."""
import re

SETTINGS = 'ProjectSettings/ProjectSettings.asset'
WEB = {'WeChat': 'HCGF_WECHAT', 'Douyin': 'HCGF_DOUYIN'}
RESERVED = {prefix + suffix for prefix in WEB.values() for suffix in ('_MINIGAME', '_SDK_INSTALLED')}


def _mapping(text, field):
    # Unity serializes these dictionaries either as {} or as one scalar per build group.
    matches = list(re.finditer(rf'^  {field}:(?: \{{\}})?\n((?:    [^\n]*\n)*)', text, re.M))
    if len(matches) != 1:
        raise ValueError('Unexpected PlayerSettings mapping: ' + field)
    match = matches[0]
    entries = {}
    for line in match[1].splitlines():
        key, sep, value = line[4:].partition(':')
        if not sep or not key or key.startswith(' ') or key in entries:
            raise ValueError('Invalid PlayerSettings entry: ' + line)
        entries[key] = value.strip()
    return match, entries


def _symbols(value):
    if value.startswith(('"', "'")) and value.endswith(value[0]):
        value = value[1:-1]
    return [s.strip() for s in value.split(';') if s.strip()]


def _keep_empty_android_icons(text, local):
    # An Editor without Android support omits the empty slots materialized by the Android Editor.
    # Only reuse its default empty block when the main game supplies no Android icons.
    section = re.compile(r'^  m_BuildTargetPlatformIcons:\n(?:  (?:- |  ).*\n)*', re.M)
    main, previous = section.search(text), section.search(local)
    if not main or not previous or '  - m_BuildTarget: Android\n' in main[0]:
        return text
    block = re.search(r'^  - m_BuildTarget: Android\n    m_Icons:\n'
                      r'(?:    - m_Textures: \[\]\n      m_Width: \d+\n      m_Height: \d+\n'
                      r'      m_Kind: \d+\n      m_SubKind: *\n)+(?=  - |\Z)', previous[0], re.M)
    if not block:
        return text
    return text[:main.end()] + block[0] + text[main.end():]


def apply_profile(project, target, existing=None):
    if target == 'Shared':
        return
    path = project / SETTINGS
    text = path.read_text()
    local_text = existing.read_text() if existing and existing.is_file() else ''
    group = {'Android': 'Android', 'iOS': 'iPhone'}.get(target, 'WebGL')
    fields = {}
    maps = {'managedStrippingLevel': 3 if target in WEB else 2}  # High / Medium
    if target == 'Android':
        text = _keep_empty_android_icons(text, local_text)
        fields['AndroidTargetArchitectures'] = 2  # ARM64
        maps['scriptingBackend'] = 1  # IL2CPP
    elif target == 'iOS':
        minimum = re.search(r'^  iOSTargetOSVersionString: (\d+)', text, re.M)
        if not minimum:
            raise ValueError('Missing iOS deployment target')
        if int(minimum[1]) < 15:
            fields['iOSTargetOSVersionString'] = '15.0'
    else:
        fields.update(stripEngineCode=1, webGLExceptionSupport=1, webGLCompressionFormat=2,
                      webGLMemorySize=256, webGLDataCaching=0, webGLThreadsSupport=0)

    for key, value in fields.items():
        text, count = re.subn(rf'^  {key}: .*$', f'  {key}: {value}', text, flags=re.M)
        if count != 1:
            raise ValueError('Unexpected PlayerSettings field: ' + key)

    maps['scriptingDefineSymbols'] = None
    for key, value in maps.items():
        match, entries = _mapping(text, key)
        if key == 'scriptingDefineSymbols':
            symbols = [s for s in _symbols(entries.get(group, '')) if s not in RESERVED]
            if target in WEB:
                symbols.append(WEB[target] + '_MINIGAME')
                # Only Unity detects installed SDK assemblies. Never infer installation from the platform.
                sdk = WEB[target] + '_SDK_INSTALLED'
                if local_text:
                    _, local = _mapping(local_text, key)
                    if sdk in _symbols(local.get(group, '')):
                        symbols.append(sdk)
            value = ';'.join(dict.fromkeys(symbols))
        entries[group] = value
        body = ''.join(f'    {k}: {entries[k]}\n' for k in sorted(entries))
        text = text[:match.start()] + f'  {key}:\n' + body + text[match.end():]
    path.write_text(text)

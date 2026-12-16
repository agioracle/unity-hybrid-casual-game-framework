#!/usr/bin/env python3
"""Export an isolated iOS project and compile an unsigned arm64 Release application."""
import json
import secrets
import time

from creation.generator import generate, project_plan
from verification.common.reports import evidence_root
from verification.common.unity import ROOT, UNITY, run_process
from verification.common.workspace import copy_cache

PROBE = """using UnityEditor;
using UnityEditor.Build.Reporting;

public static class IOSProbe
{
    public static void Run()
    {
        Game.Editor.ApplyTarget.Switch();
        var report = BuildPipeline.BuildPlayer(new[] { "Assets/Game/Scenes/Boot.unity" }, "Build/iOS", BuildTarget.iOS, BuildOptions.None);
        if (report.summary.result != BuildResult.Succeeded)
            throw new System.InvalidOperationException(report.summary.result.ToString());
        UnityEngine.Debug.Log("HCGF iOS export verified");
    }
}
"""


def check(workspace, sample):
    base = evidence_root(ROOT) / ('ios-project-' + str(time.time_ns()))
    base.mkdir(parents=True)
    print('Evidence:', base, flush=True)
    result = dict(sample=sample, status='Failed', exported=False, compiled=False, signed=False)
    try:
        probe = PROBE
        if sample:
            from verification.verify_sample import stage
            project = stage(ROOT, workspace)
            (project / 'Assets/Editor').mkdir(exist_ok=True)
            probe = probe.replace('Game.Editor.ApplyTarget.Switch()', 'HCGF.Editor.PlatformBuildMenu.SwitchToIosApp()')
            # A per-run test identity never reaches the checked-in presets.
            salt = secrets.token_hex(32)
            for preset in (project / 'Assets/Settings').glob('FrameworkSettings_*.asset'):
                preset.write_text(preset.read_text().replace('hcgf-change-me-per-game', salt))
        else:
            project = generate(workspace / 'iOS', project_plan('com.hcgf.iostest', ['economy', 'checkin'], 'iOS'))
        copy_cache(project)
        (project / 'Assets/Editor/IOSProbe.cs').write_text(probe)
        if (project / 'Temp/UnityLockfile').exists():
            raise ValueError('Editor lock on generated project')
        log = base / 'ios.log'
        path = project / 'Build/iOS/Unity-iPhone.xcodeproj'
        with (base / 'stdout.log').open('w') as stream:
            code = run_process([str(UNITY), '-batchmode', '-nographics', '-projectPath', str(project), '-buildTarget',
                                'iOS', '-executeMethod', 'IOSProbe.Run', '-quit', '-logFile', str(log)], stream, 600)
        if code or 'HCGF iOS export verified' not in log.read_text(errors='replace'):
            raise RuntimeError('Unity iOS export failed')
        if 'com.hcgf.framework in Frameworks' in (path / 'project.pbxproj').read_text():
            raise RuntimeError('UPM source directory linked as a native framework')
        result['exported'] = True
        print('Unity export passed', flush=True)
        derived = workspace / 'DerivedData'
        with (base / 'xcode.log').open('w') as stream:
            code = run_process(['xcodebuild', '-project', str(path), '-scheme', 'Unity-iPhone',
                                '-configuration', 'Release', '-destination', 'generic/platform=iOS',
                                '-derivedDataPath', str(derived), '-jobs', '4', 'CODE_SIGNING_ALLOWED=NO',
                                'CODE_SIGNING_REQUIRED=NO', 'build'], stream, 1200)
        if code or not list((derived / 'Build/Products/Release-iphoneos').glob('*.app/Info.plist')):
            raise RuntimeError('Xcode build failed or application missing')
        result.update(compiled=True, status='Passed')
        return 0
    finally:
        (base / 'report.json').write_text(json.dumps(result, indent=2) + '\n')
        print(result)

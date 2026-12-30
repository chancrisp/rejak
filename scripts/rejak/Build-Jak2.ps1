# Only native targets need the Visual Studio environment. Nothing selects a shared game or preset.
[CmdletBinding()]
param(
    [ValidateSet('All', 'Native', 'Runtime', 'Tools', 'Game', 'Edit', 'Launcher', 'Check')]
    [string]$Part = 'All',
    [ValidateRange(0, 32)][int]$Jobs = 0,
    [switch]$Rebuild
)

$ErrorActionPreference = 'Stop'
$checkout = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $checkout 'out\rejak-jak2'
$native = Join-Path $work 'native'
$picker = Join-Path $checkout 'out\launcher-jak2'
$disc = Join-Path $work 'disc\jak2'
$runtime = Join-Path $native 'bin\ReJak.exe'
$launcher = Join-Path $picker 'ReJak.Launcher.exe'
$extractor = Join-Path $native 'bin\extractor.exe'
$pinned = Join-Path $work 'bin\extractor.exe'
$textureTest = Join-Path $native 'bin\rejak-jak2-textures-test.exe'
$trialTest = Join-Path $native 'bin\rejak-jak2-trials-test.exe'
$clock = [Diagnostics.Stopwatch]::StartNew()
$locks = @()

function Assert-Jak2BuildExit([string]$Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE." }
}

function Open-Jak2BuildLock([string]$Area) {
    [void][IO.Directory]::CreateDirectory($work)
    try {
        return [IO.File]::Open((Join-Path $work "$Area.lock"), 'OpenOrCreate', 'ReadWrite', 'None')
    } catch [IO.IOException] {
        throw "Another Jak II $Area build is active. Finish it or leave the edit loop with q."
    }
}

function Test-Jak2NativeTree {
    $cache = Join-Path $native 'CMakeCache.txt'
    $graph = Join-Path $native 'build.ninja'
    if ($Rebuild -or !(Test-Path -LiteralPath $graph) -or !(Test-Path -LiteralPath $cache)) { return $false }
    $last = (Get-Item -LiteralPath $graph).LastWriteTimeUtc
    foreach ($config in @('CMakePresets.json','CMakeUserPresets.json')) {
        if ([IO.File]::Exists((Join-Path $checkout $config)) -and
            (Get-Item -LiteralPath $config).LastWriteTimeUtc -gt $last) { return $false }
    }
    $settings = [IO.File]::ReadAllLines($cache)
    return ($settings -contains 'REJAK_JAK2_DESKTOP:BOOL=ON' -and
            $settings -notcontains 'REJAK_JAK3_DESKTOP:BOOL=ON' -and
            $settings -contains 'CMAKE_BUILD_TYPE:STRING=Release' -and
            $settings -contains 'CMAKE_GENERATOR:INTERNAL=Ninja' -and
            $settings -contains "CMAKE_HOME_DIRECTORY:INTERNAL=$($checkout.Replace('\','/'))")
}

$needsNative = $Part -in @('All','Native','Runtime','Tools')
if ($needsNative -and (!(Get-Command cl.exe -ErrorAction SilentlyContinue) -or !$env:INCLUDE -or !$env:LIB)) {
    # Load the installed x64 toolchain in a child shell. Leave the user's Path,
    # SDK variables and selected game untouched, even after a failed build.
    $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
    $finder = Join-Path $installer 'vswhere.exe'
    $vs = if (Test-Path -LiteralPath $finder) {
        & $finder -latest -products '*' -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
    }
    if (!$vs) { throw 'Run the native build in x64 Developer PowerShell for Visual Studio.' }
    $shell = if ($PSEdition -eq 'Core') { 'pwsh.exe' } else { 'powershell.exe' }
    & (Join-Path $PSHOME $shell) -NoLogo -NoProfile -NonInteractive -Command {
        param($vs, $installer, $script, $part, $jobs, $rebuild)
        $ErrorActionPreference = 'Stop'
        $env:Path = $installer + ';' + $env:Path
        Import-Module (Join-Path $vs 'Common7\Tools\Microsoft.VisualStudio.DevShell.dll')
        Enter-VsDevShell -VsInstallPath $vs -SkipAutomaticLocation -DevCmdArguments '-arch=x64 -host_arch=x64 -no_logo' | Out-Null
        if (!(Get-Command cl.exe -ErrorAction SilentlyContinue) -or !$env:INCLUDE -or !$env:LIB) {
            throw 'Visual Studio could not load its x64 compiler and SDK.'
        }
        & $script -Part $part -Jobs $jobs -Rebuild:$rebuild
    } -Args $vs,$installer,$PSCommandPath,$Part,$Jobs,([bool]$Rebuild)
    Assert-Jak2BuildExit 'Visual Studio build'
    return
}

Push-Location -LiteralPath $checkout
try {
    if ($Part -ne 'Check') {
        foreach ($process in Get-Process -Name 'ReJak','ReJak.Launcher','extractor' -ErrorAction SilentlyContinue) {
            if ($process.Path -eq $launcher -and $Part -in @('Launcher','All')) {
                throw 'Close the Jak II launcher before rebuilding it.'
            }
            if ($process.Path -eq $runtime -and $Part -ne 'Launcher') {
                throw 'Close the Jak II game before changing its runtime or data.'
            }
            if ($process.Path -in @($extractor,$pinned) -and $Part -ne 'Launcher') {
                throw 'The Jak II compiler is active. Finish the build or leave the edit loop with q.'
            }
        }
    }
    if ($needsNative -or $Part -in @('Game', 'Edit')) {
        # Guard the tool DLLs even before the extractor process has started.
        $locks += Open-Jak2BuildLock 'native'
    }
    if ($needsNative) {
        # Ninja reruns CMake itself when any tracked build input changes.
        if (!(Test-Jak2NativeTree)) {
            cmake --preset Release-windows-msvc -B $native '-DCMAKE_EXPORT_COMPILE_COMMANDS=OFF' `
                '-DCMAKE_POLICY_VERSION_MINIMUM=3.5' '-DREJAK_JAK2_DESKTOP=ON' '-DREJAK_JAK3_DESKTOP=OFF'
            Assert-Jak2BuildExit 'CMake configuration'
        }
        if (!$Jobs) {
            $busy = @(Get-Process -Name 'cl','clang-cl' -ErrorAction SilentlyContinue).Count
            $cores = [int][Math]::Floor([Environment]::ProcessorCount / 2)
            $Jobs = [Math]::Max(1, [Math]::Min(6, $cores - $busy))
        }
        $targets = @(switch ($Part) {
            'Runtime' { 'ReJak' }
            'Tools'   { 'extractor' }
            default   { 'ReJak','extractor','rejak-jak2-textures-test','rejak-jak2-trials-test' }
        })
        cmake --build $native --target @targets --parallel $Jobs
        Assert-Jak2BuildExit 'Native build'
    }
    if ($Part -in @('All', 'Launcher')) {
        . (Join-Path $PSScriptRoot 'Launcher-Build.ps1')
        Invoke-Jak2LauncherBuild -Checkout $checkout -Work $work -Picker $picker -Rebuild:$Rebuild
        foreach ($edition in @('Jak II', 'Jak II Reimagined')) {
            $shortcut = Join-Path $checkout "$edition.lnk"
            if (Test-Path -LiteralPath $shortcut) { continue }
            $shell = New-Object -ComObject WScript.Shell
            $link = $shell.CreateShortcut($shortcut)
            $link.TargetPath = $launcher
            $link.Arguments = if ($edition -eq 'Jak II') { '--jak2' } else { '--jak2 --jak2-reimagined' }
            $link.WorkingDirectory = $checkout
            $link.IconLocation = (Join-Path $checkout 'game\assets\jak2\rejak.ico') + ',0'
            $link.Save()
        }
    }
    if ($Part -in @('All', 'Game', 'Edit')) {
        $locks += Open-Jak2BuildLock 'game'
        if (-not (Test-Path -LiteralPath (Join-Path $disc 'buildinfo.json') -PathType Leaf)) {
            if ($Part -ne 'All') { throw 'Import Jak II from your disc image in the launcher first.' }
            Write-Host 'Open Play Jak II.cmd and choose your Jak II ISO to build the game data.'
            return
        }
        if (-not (Test-Path -LiteralPath $extractor -PathType Leaf)) { $extractor = $pinned }
        if (-not (Test-Path -LiteralPath $extractor -PathType Leaf)) {
            throw 'Build the native tools first with -Part Native.'
        }
        $steps = @('--compile')
        if (-not (Test-Path -LiteralPath 'out\jak2\fr3\GAME.fr3') -or
            -not (Test-Path -LiteralPath 'decompiler_out\jak2\assets\game_text.txt')) {
            $steps = @('--decompile', '--compile')
        }
        $python = Get-Command python.exe -CommandType Application -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($python -and $python.Source -like '*\WindowsApps\python.exe') { $python = $null }
        if ($Part -eq 'Edit' -and (!$python -or $steps.Count -ne 1 -or $extractor -eq $pinned)) {
            throw 'Edit needs Python 3, a prepared game, and the local compiler. Run -Part Tools and -Part Game first.'
        }
        if ($python -and $steps.Count -eq 1) {
            $flags = @()
            if ($Part -eq 'Edit') { $flags += '--edit' }
            if ($Rebuild) { $flags += '--rebuild' }
            & $python.Source -B (Join-Path $PSScriptRoot 'Build-Jak2-Game.py') --project $checkout --tool $extractor --disc $disc @flags
            Assert-Jak2BuildExit 'Jak II compile'
        } else {
            $log = Join-Path $work 'build-game.log'
            & $extractor $disc --folder --game jak2 --proj-path $checkout @steps --disable-ansi > $log
            Assert-Jak2BuildExit 'Jak II compile'
            if (-not (Select-String -LiteralPath $log -Pattern 'Successfully built all |Nothing to do|Nothing needs rebuilding' -Quiet)) {
                throw "The importer did not finish the build. See $log"
            }
            Get-Content -LiteralPath $log -Tail 3
        }
    }
    if ($Part -in @('All','Check')) {
        $missing = @(
            foreach ($file in @($runtime, $launcher, 'Play Jak II.cmd', 'Play Jak II Reimagined.cmd',
                    'game\graphics\opengl_renderer\shaders\rejak2_lighting.vert',
                    'game\graphics\opengl_renderer\shaders\rejak2_lighting.frag',
                    'game\graphics\opengl_renderer\shaders\rejak2_shadow.vert',
                    'game\graphics\opengl_renderer\shaders\rejak2_shadow.frag',
                    'game\graphics\opengl_renderer\shaders\rejak2_gates.vert',
                    'game\graphics\opengl_renderer\shaders\rejak2_gates.frag',
                    'game\graphics\opengl_renderer\shaders\rejak2_lens.vert',
                    'game\graphics\opengl_renderer\shaders\rejak2_lens.frag',
                    'out\jak2\iso\KERNEL.CGO', 'out\jak2\iso\GAME.CGO', 'out\jak2\iso\TITLE.DGO',
                    'out\jak2\iso\PRI.DGO', 'out\jak2\iso\CWI.DGO', 'out\jak2\iso\VAGDIR.AYB',
                    'out\jak2\iso\VAGWAD.ENG', 'out\jak2\fr3\title.fr3', 'out\jak2\fr3\prison.fr3',
                    'out\jak2\fr3\ctywide.fr3', 'out\jak2\fr3\forexita.fr3',
                    'out\jak2\fr3\GAME.fr3', 'out\jak2\fr3\lwidec.fr3', 'out\jak2\fr3\lashgrd.fr3',
                    'out\jak2\fr3\stadblmp.fr3', 'out\jak2\fr3\consiteb.fr3')) {
                if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or
                    (Get-Item -LiteralPath $file).Length -eq 0) { $file }
            }
        )
        if ($missing.Count) { throw "Missing or empty build files: $($missing -join ', ')" }
        if ($Part -eq 'Check' -and (Test-Path -LiteralPath $textureTest -PathType Leaf)) {
            & $textureTest (Join-Path $checkout 'out\jak2\fr3')
            Assert-Jak2BuildExit 'Jak II texture check'
        }
        if (Test-Path -LiteralPath $trialTest -PathType Leaf) {
            & $trialTest
            Assert-Jak2BuildExit 'Jak II time trial check'
        }
        Write-Host "Ready to start from $(Join-Path $checkout 'Play Jak II.cmd')"
    }
}
finally {
    foreach ($handle in $locks) { $handle.Dispose() }
    Write-Host ('Jak II {0} took {1:0.00} s' -f $Part, $clock.Elapsed.TotalSeconds)
    Pop-Location
}

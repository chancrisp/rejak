# From x64 Developer PowerShell for Visual Studio. No shared preset or game selection is written.
[CmdletBinding()]
param(
    [ValidateSet('All', 'Native', 'Game', 'Launcher', 'Check')]
    [string]$Part = 'All'
)

$ErrorActionPreference = 'Stop'
$checkout = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..')).Path
$work = Join-Path $checkout 'out\rejak-jak3'
$native = Join-Path $work 'native'
$picker = Join-Path $checkout 'out\launcher-jak3'
$disc = Join-Path $work 'disc\jak3'
$buildState = Join-Path $work 'game-build.state'
$runtime = Join-Path $native 'bin\ReJak.exe'
$launcher = Join-Path $picker 'ReJak.Launcher.exe'
$extractor = Join-Path $native 'bin\extractor.exe'
$pinned = Join-Path $work 'bin\extractor.exe'

function Assert-Jak3BuildExit([string]$Step) {
    if ($LASTEXITCODE -ne 0) { throw "$Step failed with exit code $LASTEXITCODE." }
}

Push-Location -LiteralPath $checkout
try {
    if ($Part -ne 'Check') {
        foreach ($process in Get-Process -Name 'ReJak','ReJak.Launcher' -ErrorAction SilentlyContinue) {
            if ($process.Path -in @($runtime, $launcher)) {
                throw 'Close the Jak 3 launcher and game before rebuilding.'
            }
        }
    }
    if ($Part -in @('All', 'Native')) {
        if (-not (Get-Command 'cl.exe' -ErrorAction SilentlyContinue)) {
            throw 'Run the native build in x64 Developer PowerShell for Visual Studio.'
        }
        # Quote the policy version so PowerShell keeps the decimal in a single argument.
        cmake --preset Release-windows-msvc -B $native '-DCMAKE_EXPORT_COMPILE_COMMANDS=OFF' `
            '-DCMAKE_POLICY_VERSION_MINIMUM=3.5' '-DREJAK_JAK3_DESKTOP=ON'
        Assert-Jak3BuildExit 'CMake configuration'
        $targets = @('ReJak')
        if (-not (Test-Path -LiteralPath $pinned -PathType Leaf)) { $targets += 'extractor' }
        cmake --build $native --target @targets --parallel 2
        Assert-Jak3BuildExit 'Native build'
    }
    if ($Part -in @('All', 'Launcher')) {
        $out = $picker.Replace('\', '/') + '/'
        $obj = $work.Replace('\', '/') + '/obj/launcher/'
        dotnet build launcher/ReJak.Launcher.csproj -c Release -m:2 --nologo `
            "-p:OutputPath=$out" "-p:BaseIntermediateOutputPath=$obj" `
            -p:ReJakJak3Desktop=true -p:NuGetAudit=false
        Assert-Jak3BuildExit 'Launcher build'
        $shortcut = Join-Path $checkout 'Jak 3.lnk'
        if (-not (Test-Path -LiteralPath $shortcut)) {
            $shell = New-Object -ComObject WScript.Shell
            $link = $shell.CreateShortcut($shortcut)
            $link.TargetPath = $launcher
            $link.Arguments = '--jak3'
            $link.WorkingDirectory = $checkout
            $link.IconLocation = (Join-Path $checkout 'game\assets\jak3\rejak.ico') + ',0'
            $link.Save()
        }
    }
    if ($Part -in @('All', 'Game')) {
        if (-not (Test-Path -LiteralPath (Join-Path $disc 'buildinfo.json') -PathType Leaf)) {
            if ($Part -eq 'Game') { throw 'Import Jak 3 from your disc image in the launcher first.' }
            Write-Host 'Open Play Jak 3.cmd and choose your Jak 3 ISO to build the game data.'
            return
        }
        if (-not (Test-Path -LiteralPath $extractor -PathType Leaf)) { $extractor = $pinned }
        if (-not (Test-Path -LiteralPath $extractor -PathType Leaf)) {
            $extractor = Join-Path $checkout 'out\build\Release\bin\extractor.exe'
        }
        if (-not (Test-Path -LiteralPath $extractor -PathType Leaf)) {
            throw 'Build the native tools first with -Part Native.'
        }
        # Share the launcher's lock and completion marker, including when rebuilding after a crash.
        $guard = [IO.File]::Open((Join-Path $work 'import.lock'), 'OpenOrCreate', 'Write', 'None')
        try {
            $steps = @('--compile')
            if (((Test-Path -LiteralPath $buildState) -and [IO.File]::ReadAllText($buildState).Trim() -ne 'complete') -or
                -not (Test-Path -LiteralPath 'out\jak3\fr3\GAME.fr3') -or
                -not (Test-Path -LiteralPath 'decompiler_out\jak3\assets\game_text.txt')) {
                $steps = @('--decompile', '--compile')
            }
            $log = Join-Path $work 'build-game.log'
            [IO.File]::WriteAllText($buildState, 'building')
            & $extractor $disc --folder --game jak3 --proj-path $checkout @steps --disable-ansi > $log
            Assert-Jak3BuildExit 'Jak 3 compile'
            if (-not (Select-String -LiteralPath $log -SimpleMatch 'Successfully built all ' -Quiet)) {
                throw "The importer did not finish the build. See $log"
            }
            [IO.File]::WriteAllText($buildState, 'complete')
            Get-Content -LiteralPath $log -Tail 3
        }
        finally { $guard.Dispose() }
    }
    if ($Part -in @('All','Check')) {
        if ((Test-Path -LiteralPath $buildState) -and [IO.File]::ReadAllText($buildState).Trim() -ne 'complete') {
            throw 'The last Jak 3 build was interrupted. Rebuild with -Part Game.'
        }
        $missing = @(
            foreach ($file in @($runtime, $launcher, 'Play Jak 3.cmd',
                    'out\jak3\iso\KERNEL.CGO', 'out\jak3\iso\GAME.CGO', 'out\jak3\iso\TITLE.DGO',
                    'out\jak3\iso\WIN.DGO', 'out\jak3\iso\WCA.DGO', 'out\jak3\iso\VAGDIR.AYB',
                    'out\jak3\iso\VAGWAD.ENG', 'out\jak3\iso\VAGWAD.INT',
                    'out\jak3\fr3\title.fr3', 'out\jak3\fr3\wasintro.fr3',
                    'out\jak3\fr3\wascitya.fr3', 'out\jak3\iso\INTROCST.DGO',
                    'out\jak3\fr3\GAME.fr3', 'out\jak3\iso\0COMMON.TXT',
                    'game\graphics\opengl_renderer\shaders\collision.frag')) {
                if (-not (Test-Path -LiteralPath $file -PathType Leaf) -or
                    (Get-Item -LiteralPath $file).Length -eq 0) { $file }
            }
        )
        if ($missing.Count) { throw "Missing or empty build files: $($missing -join ', ')" }
        Write-Host "Ready to start from $(Join-Path $checkout 'Play Jak 3.cmd')"
    }
}
finally {
    Pop-Location
}

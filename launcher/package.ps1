# Makes the ReJak download: the game program, the launcher and the Jak 1 project files, without any disc files.
# Run it in an x64 Developer PowerShell. The result stays on this PC, in a new folder under out/package.
param([switch]$SkipNativeBuild)

$ErrorActionPreference = 'Stop'
$root = (Split-Path $PSScriptRoot).Replace('\', '/')
$native = "$root/out/build/Package"
$package = "$root/out/package/$(Get-Date -Format 'yyyyMMdd-HHmmss')"
$folder = "$package/ReJak"

function Invoke-Tool([string]$tool, [string[]]$arguments) {
    & $tool @arguments
    if ($LASTEXITCODE -ne 0) { throw "$tool failed with code $LASTEXITCODE." }
}

# The everyday build needs the Visual C++ runtime and a folder of DLLs. This one only needs Windows.
if (!$SkipNativeBuild) {
    if (!(Test-Path "$native/build.ninja")) {
        Invoke-Tool cmake @('-S', $root, '-B', $native, '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release',
            '-DCMAKE_C_COMPILER=clang', '-DCMAKE_CXX_COMPILER=clang++', '-DSTATICALLY_LINK=ON',
            '-DZYDIS_BUILD_SHARED_LIB=OFF', '-DVIDEO_PLAYBACK=OFF', '-DINSTALL_GTEST=OFF', '-DCMAKE_POLICY_DEFAULT_CMP0091=NEW',
            '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded')
    }
    Invoke-Tool cmake @('--build', $native, '--target', 'ReJak', 'extractor', '--parallel', '8')
}

New-Item -ItemType Directory "$folder/bin", "$folder/data", "$folder/licenses" | Out-Null
Copy-Item "$native/bin/ReJak.exe" $folder
Copy-Item "$native/bin/extractor.exe" "$folder/bin"

# Includes .NET, so players have nothing to install. A new build folder each time, because an incremental
# build can miss replaced pictures. out/launcher stays as it is.
Invoke-Tool dotnet @('publish', "$root/launcher/ReJak.Launcher.csproj", '-c', 'Release', '-r', 'win-x64', '--self-contained',
    '-o', "$folder/launcher", "-p:OutputPath=$package/build/bin/",
    "-p:BaseIntermediateOutputPath=$package/build/obj/", '-p:DebugType=none',
    '-p:SatelliteResourceLanguages=en', '-p:NuGetAudit=false', '-v', 'quiet', '-nologo')

# Files Git tracks or would add, so nothing generated or private can slip in.
$sources = 'goal_src/goal-lib.gc', 'goal_src/goos-lib.gs', 'goal_src/common', 'goal_src/jak1', 'decompiler/config/jak1',
    'custom_assets/jak1', 'game/assets/jak1', 'game/assets/sdl_controller_db.txt', 'game/assets/fonts/NotoSansJP-Medium.ttf',
    'game/assets/fonts/OFL.txt', 'game/graphics/opengl_renderer/shaders'
$files = git -C $root -c core.quotepath=off ls-files --cached --others --exclude-standard -- $sources |
    Sort-Object -Unique | Where-Object { Test-Path -LiteralPath "$root/$_" }
if ($LASTEXITCODE -ne 0 -or !$files) { throw 'Git could not list the project files.' }
foreach ($file in $files) {
    $target = "$folder/data/$file"
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::Copy("$root/$file", $target)
}

# The launcher rebuilds the player's game files when this changes.
$hash = [Security.Cryptography.IncrementalHash]::CreateHash('SHA256')
foreach ($file in @($files | ForEach-Object { "data/$_" }) + 'bin/extractor.exe') {
    $hash.AppendData([Text.Encoding]::UTF8.GetBytes("$file`n"))
    $hash.AppendData([IO.File]::ReadAllBytes("$folder/$file"))
}
$build = [BitConverter]::ToString($hash.GetHashAndReset()).Replace('-', '').Substring(0, 16).ToLowerInvariant()
[IO.File]::WriteAllText("$folder/data/build-id.txt", "$build`n")

$dotnet = Split-Path (Get-Command dotnet).Source
Copy-Item "$root/LICENSE" "$folder/licenses/ReJak.txt"
Copy-Item "$root/launcher/third-party.txt" "$folder/licenses/Libraries.txt"
Copy-Item "$dotnet/LICENSE.txt" "$folder/licenses/NET.txt"
Copy-Item "$dotnet/ThirdPartyNotices.txt" "$folder/licenses/NET libraries.txt"

# Stop if anything from a disc, a save or this PC got in.
$private = @($env:USERNAME, $env:COMPUTERNAME, (Split-Path $env:USERPROFILE -Leaf), (git -C $root config user.name),
    (git -C $root config user.email)) | Where-Object { $_ -and $_.Length -gt 3 } | Sort-Object -Unique
$latin = [Text.Encoding]::GetEncoding(28591)
foreach ($file in [IO.Directory]::EnumerateFiles($folder, '*', 'AllDirectories')) {
    if ($file -match '\.(iso|cgo|dgo|vis|str|sbk|mus|txt\.bin|wad|ayb|iop|irx|fr3|go|bin|pdb)$' -or $file -match 'VAGWAD|buildinfo\.json') {
        throw "This file must not be in the download: $file"
    }
    if ($file -match '\\launcher\\(?!ReJak\.)') { continue } # Microsoft's own .NET files.
    $text = $latin.GetString([IO.File]::ReadAllBytes($file))
    foreach ($word in $private) {
        $wide = $latin.GetString([Text.Encoding]::Unicode.GetBytes($word))
        if ($text.IndexOf($word, [StringComparison]::OrdinalIgnoreCase) -ge 0 -or $text.IndexOf($wide, [StringComparison]::OrdinalIgnoreCase) -ge 0) {
            throw "This file names this PC or its owner: $file"
        }
    }
}

# Another PC won't have the developer tools or the Visual C++ runtime.
foreach ($program in "$folder/ReJak.exe", "$folder/bin/extractor.exe") {
    if ($latin.GetString([IO.File]::ReadAllBytes($program)) -match '(?i)(vcruntime|msvcp)\d+\w*\.dll') {
        throw "$program needs $($Matches[0]). Remove out/build/Package/CMakeCache.txt and run this again."
    }
    $start = New-Object Diagnostics.ProcessStartInfo $program, '--help'
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.EnvironmentVariables['PATH'] = "$env:SystemRoot\System32"
    $start.RedirectStandardOutput = $true
    $process = [Diagnostics.Process]::Start($start)
    $null = $process.StandardOutput.ReadToEndAsync()
    if (!$process.WaitForExit(20000)) { $process.Kill(); throw "$program doesn't start by itself." }
    if ($process.ExitCode -ne 0) { throw "$program stopped with code $($process.ExitCode)." }
}

Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = "$package/ReJak.zip"
[IO.Compression.ZipFile]::CreateFromDirectory($folder, $zip, [IO.Compression.CompressionLevel]::Optimal, $true)
$count = [IO.Directory]::GetFiles($folder, '*', 'AllDirectories').Length
"{0}`n{1:N0} files, {2:N0} MB. Build {3}." -f $zip, $count, ((Get-Item $zip).Length / 1MB), $build

# Builds the Windows trilogy download without disc data. Python 3 is only used on this build PC.
# Run it in an x64 Developer PowerShell. The result stays on this PC, in a new folder under out/package.
param([switch]$SkipNativeBuild)

$ErrorActionPreference = 'Stop'
$root = (Split-Path $PSScriptRoot).Replace('\', '/')
$native = "$root/out/build/Package"
$version = '0.2.2.1'
$label = "v$version-beta" # Also the release tag.
$package = "$root/out/package/$label-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
$folder = "$package/ReJak"

function Invoke-Tool([string]$tool, [string[]]$arguments) {
    & $tool @arguments
    if ($LASTEXITCODE -ne 0) { throw "$tool failed with code $LASTEXITCODE." }
}

# The everyday build needs the Visual C++ runtime and a folder of DLLs. This one only needs Windows.
if (!$SkipNativeBuild) {
    $options = @()
    if (!(Test-Path "$native/build.ninja") -or
        !(Select-String -LiteralPath "$native/CMakeCache.txt" -Pattern "^REJAK_PACKAGE_VERSION:STRING=$([regex]::Escape($label))$" -Quiet)) {
        $options = '-G', 'Ninja', '-DCMAKE_BUILD_TYPE=Release',
            '-DCMAKE_C_COMPILER=clang', '-DCMAKE_CXX_COMPILER=clang++', '-DSTATICALLY_LINK=ON',
            '-DZYDIS_BUILD_SHARED_LIB=OFF', '-DVIDEO_PLAYBACK=OFF', '-DINSTALL_GTEST=OFF', '-DCMAKE_POLICY_DEFAULT_CMP0091=NEW',
            '-DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded', "-DREJAK_PACKAGE_VERSION:STRING=$label"
    }
    # Always configure, because that is what writes the current commit into the programs.
    Invoke-Tool cmake (@('-S', $root, '-B', $native) + $options)
    Invoke-Tool cmake @('--build', $native, '--target', 'ReJak', 'extractor', 'rejak-atlas', '--parallel', '8')
}
if ((Get-Item -LiteralPath "$native/bin/ReJak.exe").VersionInfo.ProductVersion -ne $label) {
    throw "The native game must be built for $label. Run the package script without -SkipNativeBuild."
}

New-Item -ItemType Directory "$folder/bin", "$folder/data", "$folder/licenses" | Out-Null
Copy-Item "$native/bin/ReJak.exe" $folder
Copy-Item "$native/bin/extractor.exe" "$folder/bin"
Copy-Item "$native/bin/rejak-atlas.exe" "$folder/bin"
Copy-Item "$root/launcher/Readme.txt" "$folder/Readme.txt"
[IO.File]::WriteAllText("$folder/version.txt", "$label`r`n")

# Includes .NET, so players have nothing to install. A new build folder each time, because an incremental
# build can miss replaced pictures. out/launcher stays as it is.
Invoke-Tool dotnet @('publish', "$root/launcher/ReJak.Launcher.csproj", '-c', 'Release', '-r', 'win-x64', '--self-contained',
    '-o', "$folder/launcher", "-p:OutputPath=$package/build/bin/",
    "-p:BaseIntermediateOutputPath=$package/build/obj/", '-p:DebugType=none',
    "-p:Version=$version", '-p:IncludeSourceRevisionInInformationalVersion=false',
    '-p:SatelliteResourceLanguages=en', '-p:NuGetAudit=false', '-v', 'quiet', '-nologo')

# Only Git-tracked inputs. Never copy a developer's extracted atlas, menu textures or disc folders.
$sources = 'goal_src/goal-lib.gc', 'goal_src/goos-lib.gs', 'goal_src/common',
    'game/assets/sdl_controller_db.txt', 'game/assets/fonts', 'game/graphics/opengl_renderer/shaders'
$titles = 'jak1', 'jak2', 'jak3'
foreach ($title in $titles) {
    $sources += "goal_src/$title", "decompiler/config/$title", "custom_assets/$title", "game/assets/$title"
}
$files = git -C $root -c core.quotepath=off ls-files --cached -- $sources |
    Sort-Object -Unique | Where-Object { $_ -notmatch '\.(py|js|md|rc)$' }
if ($LASTEXITCODE -ne 0 -or !$files) { throw 'Git could not list the project files.' }
foreach ($file in $files) {
    $target = "$folder/data/$file"
    [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($target)) | Out-Null
    [IO.File]::Copy("$root/$file", $target)
}
Invoke-Tool python @('-B', "$root/scripts/rejak/Build-Atlas.py", '--recipes', "$folder/data")
if (!(Test-Path -LiteralPath "$folder/data/game/assets/fonts/jak2_jak3_korean_db.json" -PathType Leaf)) {
    throw 'The sequel text compiler requires the Korean character database.'
}
foreach ($title in $titles) {
    foreach ($required in "goal_src/$title/game.gp", "decompiler/config/$title/${title}_config.jsonc", "atlas/$title.json") {
        if (!(Test-Path -LiteralPath "$folder/data/$required" -PathType Leaf)) { throw "Missing $required" }
    }
    $files += "atlas/$title.json"
}

# The launcher rebuilds the player's game files when this changes. The importer and map reader count by
# their source, because the programs also hold the commit and build time, which change every release.
$tools = 'common', 'decompiler', 'goalc', 'game/sound', 'game/common', 'third-party', 'scripts/rejak/atlas-mesh.cpp', 'CMakeLists.txt'
if (git -C $root status --porcelain --untracked-files=no -- $tools) { throw 'Commit the changes to the setup tools first.' }
$trees = git -C $root rev-parse @($tools | ForEach-Object { "HEAD:$_" })
if ($LASTEXITCODE -ne 0) { throw 'Git could not identify the setup tools.' }
$hash = [Security.Cryptography.IncrementalHash]::CreateHash('SHA256')
$hash.AppendData([Text.Encoding]::UTF8.GetBytes("$($trees -join "`n")`n"))
foreach ($file in $files | ForEach-Object { "data/$_" }) {
    $hash.AppendData([Text.Encoding]::UTF8.GetBytes("$file`n"))
    $hash.AppendData([IO.File]::ReadAllBytes("$folder/$file"))
}
$makers = 'DiscArt.cs', 'DiscSounds.cs', 'ReplayLibrary.cs', 'Download/DiscMenu.cs', 'Download/DownloadAssets.cs', 'Download/AtlasPlate.cs'
foreach ($file in $makers) {
    $hash.AppendData([IO.File]::ReadAllBytes("$root/launcher/$file"))
}
$build = [BitConverter]::ToString($hash.GetHashAndReset()).Replace('-', '').Substring(0, 16).ToLowerInvariant()
# These builds make the same game files as an earlier release. Keep its name so its players don't rebuild.
$known = @{
    '5542b799a19a050c' = '516136d3eaf5d6c9' # Beta 0.2
    '43180275b206e7ff' = '942225cb5794bad6' # Beta 0.2.2. Only the trophy sound's playback changed.
}
if ($known[$build]) { $build = $known[$build] }
[IO.File]::WriteAllText("$folder/data/build-id.txt", "$build`n")

# When only game code or shaders changed since a player's build, the launcher keeps the converted levels
# and textures and just compiles. Everything else counts here, including the tools and project files.
$hash = [Security.Cryptography.IncrementalHash]::CreateHash('SHA256')
$hash.AppendData([Text.Encoding]::UTF8.GetBytes("$($trees -join "`n")`n"))
foreach ($file in $files | Where-Object { $_ -notmatch '^goal_src/.+\.gc$|^game/graphics/opengl_renderer/shaders/' }) {
    $hash.AppendData([Text.Encoding]::UTF8.GetBytes("$file`n"))
    $hash.AppendData([IO.File]::ReadAllBytes("$folder/data/$file"))
}
foreach ($file in $makers) { $hash.AppendData([IO.File]::ReadAllBytes("$root/launcher/$file")) }
$converted = [BitConverter]::ToString($hash.GetHashAndReset()).Replace('-', '').Substring(0, 16).ToLowerInvariant()
$known = @{ 'd6289a7e587dcaca' = '5e73156828e1c373' } # The same trophy sound change.
if ($known[$converted]) { $converted = $known[$converted] }
# Every released build and its converted files. Add each release here.
$released = [ordered]@{
    '516136d3eaf5d6c9' = '5e73156828e1c373' # Beta 0.2 and 0.2.1
    '942225cb5794bad6' = '5e73156828e1c373' # Beta 0.2.2 and 0.2.2.1
}
$updates = @($build) + @($released.Keys | Where-Object { $_ -ne $build -and $released[$_] -eq $converted })
[IO.File]::WriteAllText("$folder/data/code-update.txt", ($updates -join "`n") + "`n")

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
    $relative = $file.Substring($folder.Length).Replace('\', '/')
    if ($file -match '\.(iso|cgo|dgo|vis|str|sbk|mus|txt\.bin|wad|ayb|iop|irx|fr3|go|bin|pdb|sav|tri|mp3|mp4|ogg)$' -or
        $relative -match 'VAGWAD|buildinfo\.json|/(iso_data|decompiler_out|out|saves|\.rejak[^/]*)/') {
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
foreach ($program in "$folder/ReJak.exe", "$folder/bin/extractor.exe", "$folder/bin/rejak-atlas.exe") {
    if ($latin.GetString([IO.File]::ReadAllBytes($program)) -match '(?i)(vcruntime|msvcp)\d+\w*\.dll') {
        throw "$program needs $($Matches[0]). Remove out/build/Package/CMakeCache.txt and run this again."
    }
    $start = New-Object Diagnostics.ProcessStartInfo $program, '--help'
    $start.WorkingDirectory = $folder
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
$digest = (Get-FileHash -LiteralPath $zip -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText("$zip.sha256", "$digest  ReJak.zip`n")
Invoke-Tool python @('-B', "$root/launcher/tests/verify-package.py", $zip, $label)
$count = [IO.Directory]::GetFiles($folder, '*', 'AllDirectories').Length
"{0}`n{1:N0} files, {2:N0} MB. Build {3}, converted files {4}. Code-only update from: {5}." -f $zip, $count, ((Get-Item $zip).Length / 1MB), $build,
    $converted, $(if ($updates.Count -gt 1) { $updates[1..($updates.Count - 1)] -join ', ' } else { 'none' })

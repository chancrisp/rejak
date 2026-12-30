# Dot-source from Build-Jak2.ps1. The cache belongs to this checkout's Jak II output only.
function Invoke-Jak2LauncherBuild {
    [CmdletBinding()]
    param(
        [Parameter(Mandatory)][string]$Checkout,
        [Parameter(Mandatory)][string]$Work,
        [Parameter(Mandatory)][string]$Picker,
        [switch]$Rebuild
    )
    $ErrorActionPreference = 'Stop'
    $source = Join-Path $Checkout 'launcher'
    $project = Join-Path $source 'ReJak.Launcher.csproj'
    $obj = Join-Path $Work 'obj\launcher'
    $stamp = Join-Path $Work 'obj\launcher.inputs'
    $helper = $PSCommandPath

    function Get-LauncherHashes([string[]]$Paths) {
        $hashes = Get-FileHash -LiteralPath ($Paths | Sort-Object -Unique) -Algorithm SHA256
        return ($hashes | ForEach-Object { "$($_.Hash) $($_.Path)" }) -join [Environment]::NewLine
    }

    function Get-LauncherInputs {
        try {
            # Only model the current SDK's default items and simple literal resources.
            # A new import, package, custom target or dynamic path needs MSBuild evaluation.
            [xml]$xml = [IO.File]::ReadAllText($project)
            $known = 'OutputType','TargetFramework','UseWPF','Nullable','ImplicitUsings',
                     'ApplicationIcon','OutputPath','AppendTargetFrameworkToOutputPath'
            if ($xml.DocumentElement.NamespaceURI -or $xml.Project.Sdk -ne 'Microsoft.NET.Sdk' -or
                $xml.SelectSingleNode('/Project/*[not(self::PropertyGroup or self::ItemGroup)]') -or
                $xml.SelectSingleNode('//ItemGroup/*[not(self::Resource or self::EmbeddedResource or self::Compile)]') -or
                -not $xml.SelectSingleNode("//Compile[@Remove='tests/**/*.cs;obj/**/*.cs']") -or
                ($xml.SelectNodes('//PropertyGroup/*') | Where-Object { $_.Name -notin $known })) { return }
            $files = @($project, $helper)
            $imports = 'Directory.Build.props','Directory.Build.targets','Directory.Packages.props',
                       'Directory.Build.rsp','global.json','NuGet.config','ReJak.Launcher.csproj.user'
            for ($dir = Get-Item -LiteralPath $source; $dir; $dir = $dir.Parent) {
                foreach ($name in $imports) {
                    if ([IO.File]::Exists((Join-Path $dir.FullName $name))) { return }
                }
                $config = Join-Path $dir.FullName '.editorconfig'
                if ([IO.File]::Exists($config)) { $files += $config }
            }
            foreach ($item in $xml.SelectNodes('//ApplicationIcon | //ItemGroup/*/@Include')) {
                foreach ($path in $item.get_InnerText().Split(';')) {
                    if ($path -match '[$@%*?]' -or [IO.Path]::IsPathRooted($path)) { return }
                    $file = [IO.Path]::GetFullPath((Join-Path $source $path))
                    if (-not $file.StartsWith("$Checkout\", [StringComparison]::OrdinalIgnoreCase)) { return }
                    $files += $file
                }
            }
            $files += Get-ChildItem -LiteralPath $source -Recurse -File -Force | Where-Object {
                $_.Extension -in '.cs','.xaml','.resx','.editorconfig','.globalconfig' -and
                $_.FullName.Substring($source.Length + 1) -notmatch '^(tests\\)?(bin|obj)\\|^tests\\.*\.cs$'
            } | Select-Object -ExpandProperty FullName

            # SourceLink embeds HEAD. Detect SDK changes without starting dotnet on a hit.
            $revision = git -C $Checkout rev-parse --verify HEAD 2>$null
            if ($LASTEXITCODE -ne 0 -or -not $revision -or $env:MSBuildSDKsPath -or $env:ReJakJak3Desktop -or
                $env:DirectoryBuildPropsPath -or $env:DirectoryBuildTargetsPath -or $env:CustomAfterMicrosoftCommonTargets -or
                $env:CustomBeforeMicrosoftCommonTargets -or $env:DOTNET_MSBUILD_SDK_RESOLVER_SDKS_DIR) { return }
            $hostPath = (Get-Command dotnet.exe -CommandType Application).Source
            $sdks = Get-ChildItem -LiteralPath (Join-Path (Split-Path $hostPath) 'sdk') -Directory
            if (-not $sdks) { return }
            $versions = $sdks | ForEach-Object { "$($_.Name) $($_.LastWriteTimeUtc.Ticks)" }
            return ($revision, ($versions -join ','), (Get-LauncherHashes ($files + $hostPath))) -join [Environment]::NewLine
        } catch { Write-Verbose "Launcher input check unavailable. $_" }
    }

    function Get-LauncherProducts {
        try {
            $files = foreach ($suffix in 'exe','dll','pdb','deps.json','runtimeconfig.json') {
                Join-Path $Picker "ReJak.Launcher.$suffix"
            }
            $restore = 'project.assets.json','project.nuget.cache','ReJak.Launcher.csproj.nuget.dgspec.json',
                       'ReJak.Launcher.csproj.nuget.g.props','ReJak.Launcher.csproj.nuget.g.targets'
            $files += foreach ($name in $restore) {
                Join-Path $obj $name
            }
            return Get-LauncherHashes $files
        } catch { Write-Verbose "Launcher output check unavailable. $_" }
    }

    [void][IO.Directory]::CreateDirectory($obj)
    $lock = [IO.File]::Open("$stamp.lock", 'OpenOrCreate', 'ReadWrite', 'None')
    try {
        $before = Get-LauncherInputs
        $cached = $before -and [IO.File]::Exists($stamp)
        if ($cached -and -not $Rebuild) {
            $products = Get-LauncherProducts
            try { $lastBuild = [IO.File]::ReadAllText($stamp) } catch { $lastBuild = $null }
            if ($products -and $lastBuild -ceq ($before + [Environment]::NewLine + $products)) {
                Write-Host 'Jak II launcher inputs and outputs verified. Skipping build.'
                return
            }
        }

        # A mismatched stamp can mean a restored file with an old timestamp or a damaged output.
        $arguments = @('build', $project, '-c', 'Release', '-m:2', '--nologo',
            "-p:OutputPath=$($Picker.Replace('\','/'))/", "-p:BaseIntermediateOutputPath=$($obj.Replace('\','/'))/",
            '-p:ReJakJak2Desktop=true', '-p:NuGetAudit=false')
        if ($Rebuild -or $cached) { $arguments += '--no-incremental' }
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "Launcher build failed with exit code $LASTEXITCODE." }
        if ($before -and $before -ceq (Get-LauncherInputs)) {
            $products = Get-LauncherProducts
            if ($products) { [IO.File]::WriteAllText($stamp, $before + [Environment]::NewLine + $products) }
        }
    } finally { $lock.Dispose() }
}

[CmdletBinding()]
param(
    [switch]$Installer,
    [string]$Compiler,
    [string]$Toolchain,
    [string]$RuntimeVersion
)
$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Push-Location $PSScriptRoot
$previousTarget = $env:CARGO_TARGET_DIR
try {
    $env:CARGO_TARGET_DIR = Join-Path $PSScriptRoot 'target\engine'
    $rust = @()
    if ($Toolchain) { $rust = @("+$Toolchain") }
    $triple = (rustc @rust -vV | Select-String '^host: ').Line.Substring(6)
    if ($triple -notmatch '^x86_64-pc-windows-(gnu|msvc)$') { throw "Expected Windows x64, found $triple" }
    $manifest = 'engine\Cargo.toml'
    cargo @rust build --release --locked --manifest-path $manifest
    if ($LASTEXITCODE) { throw 'Rust build failed' }

    $out = Join-Path $PSScriptRoot 'target\publish'
    if (Test-Path -LiteralPath $out) {
        # Never include leftover DLLs from a different SDK or a previous build.
        $old = 'publish-' + [guid]::NewGuid()
        Rename-Item -LiteralPath $out -NewName $old
    }
    $options = @()
    if ($RuntimeVersion) { $options = @("-p:RuntimeFrameworkVersion=$RuntimeVersion") }
    dotnet publish desktop\Search.csproj --disable-build-servers -c Release -r win-x64 --self-contained true -o $out @options
    if ($LASTEXITCODE) { throw 'Desktop publish failed' }
    Copy-Item target\engine\release\fast-index.exe $out
    Copy-Item LICENSE $out
    foreach ($file in 'coreclr.dll','hostfxr.dll','System.Windows.Forms.dll','FastSearch.exe','fast-index.exe') {
        if (!(Test-Path (Join-Path $out $file))) { throw "Missing runtime file $file" }
    }

    $notices = New-Item -ItemType Directory -Force "$out\notices"
    $packages = cargo @rust metadata --locked --offline --manifest-path $manifest --filter-platform $triple --format-version 1 | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Could not collect crate notices' }
    foreach ($pkg in $packages.packages) {
        if (!$pkg.source) { continue }
        $dir = New-Item -ItemType Directory -Force (Join-Path $notices.FullName "$($pkg.name)-$($pkg.version)")
        "$($pkg.name) $($pkg.version) | $($pkg.license) | $($pkg.repository)" | Set-Content "$dir\source.txt" -Encoding UTF8
        Get-ChildItem (Split-Path $pkg.manifest_path) -File |
            Where-Object Name -Match '^(licen[cs]e|copying|notice|unlicense)' | Copy-Item -Destination $dir.FullName
    }
    $stdlib = Join-Path (rustc @rust --print sysroot) 'share\doc\rust'
    Copy-Item "$stdlib\COPYRIGHT-library.html" $notices.FullName
    Copy-Item "$stdlib\licenses" $notices.FullName -Recurse
    $assets = Get-Content desktop\obj\project.assets.json -Raw | ConvertFrom-Json
    $cache = $assets.packageFolders.PSObject.Properties.Name | Select-Object -First 1
    $runtime = (Get-Content "$out\FastSearch.runtimeconfig.json" -Raw | ConvertFrom-Json).runtimeOptions.includedFrameworks
    foreach ($framework in $runtime) {
        $id = $framework.name.ToLowerInvariant() + '.runtime.win-x64'
        $dir = Join-Path $cache "$id\$($framework.version)"
        Get-ChildItem $dir -File | Where-Object Name -Match '^(license|third-party)' | ForEach-Object {
            Copy-Item $_.FullName "$notices\$id-$($_.Name)"
        }
    }
    if ($Installer) {
        if (!$Compiler) { $Compiler = (Get-Command ISCC.exe).Source }
        & $Compiler /Qp installer\Search.iss
        if ($LASTEXITCODE) { throw 'Installer compilation failed' }
        $setup = Get-Item 'dist\FastSearch-0.1.0-win-x64-setup.exe'
        "$((Get-FileHash $setup.FullName).Hash.ToLowerInvariant())  $($setup.Name)" |
            Set-Content dist\SHA256SUMS.txt -Encoding ascii
    }
} finally {
    $env:CARGO_TARGET_DIR = $previousTarget
    Pop-Location
}

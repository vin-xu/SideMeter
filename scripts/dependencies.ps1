# Verify the pinned archive on every build, including offline cache hits.
function Get-VerifiedArchive([string]$Name, [string]$Uri, [string]$Sha256, [string]$Cache) {
    [IO.Directory]::CreateDirectory($Cache) | Out-Null
    $archive = Join-Path $Cache $Name
    if (!(Test-Path -LiteralPath $archive)) {
        $temp = Join-Path $Cache ([guid]::NewGuid().ToString('N') + '.download')
        try {
            [Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
            Invoke-WebRequest -UseBasicParsing -Uri $Uri -OutFile $temp
            if ((Get-FileHash -LiteralPath $temp).Hash -ne $Sha256) { throw "Checksum mismatch for $Name" }
            try { [IO.File]::Move($temp, $archive) }
            catch [IO.IOException] { if (!(Test-Path -LiteralPath $archive)) { throw } }
        } finally { [IO.File]::Delete($temp) }
    }
    if ((Get-FileHash -LiteralPath $archive).Hash -ne $Sha256) { throw "Checksum mismatch: $archive" }
    return $archive
}

function Get-WebViewPackage([string]$Cache) {
    $version = '1.0.2903.40'
    $uri = "https://api.nuget.org/v3-flatcontainer/microsoft.web.webview2/$version/microsoft.web.webview2.$version.nupkg"
    Get-VerifiedArchive 'webview2.nupkg' $uri 'EF128016DD1E51C59178C827ED5B8AA3322C57AFA8675D930F8109505542AD74' $Cache
}

function Get-FrameworkReferences([string]$Cache,[string]$Work) {
    $installed=Join-Path ${env:ProgramFiles(x86)} 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.6.2'
    if (Test-Path -LiteralPath (Join-Path $installed 'mscorlib.dll')) { return $installed }
    $id='microsoft.netframework.referenceassemblies.net462'
    $uri="https://api.nuget.org/v3-flatcontainer/$id/1.0.3/$id.1.0.3.nupkg"
    $archive=Get-VerifiedArchive 'net462-reference.nupkg' $uri 'EE692A845743500910855D4C330CA6E9EF87C16E16F740E4474D187185D66E21' $Cache
    $target=Join-Path $Work 'reference'
    [IO.Compression.ZipFile]::ExtractToDirectory($archive,$target)
    return (Join-Path $target 'build\.NETFramework\v4.6.2')
}

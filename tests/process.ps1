function Invoke-TestProcess([string]$File, [string[]]$Arguments, [int]$TimeoutSeconds=120) {
    $info = [Diagnostics.ProcessStartInfo]::new()
    $info.FileName = $File
    $info.Arguments = ($Arguments | ForEach-Object { '"' + $_ + '"' }) -join ' '
    $info.UseShellExecute = $false
    $info.CreateNoWindow = $true
    $info.RedirectStandardError = $true
    $info.RedirectStandardOutput = $true
    $p = [Diagnostics.Process]::Start($info)
    try {
        $stdout = $p.StandardOutput.ReadToEndAsync()
        $stderr = $p.StandardError.ReadToEndAsync()
        if (!$p.WaitForExit(1000*$TimeoutSeconds)) { $p.Kill(); $p.WaitForExit(); throw "Timed out: $File" }
        $outputText = $stdout.GetAwaiter().GetResult()
        if ($outputText) { Write-Host $outputText.TrimEnd() }
        $errorText = $stderr.GetAwaiter().GetResult()
        if ($p.ExitCode -ne 0) { throw "Test process failed ($($p.ExitCode)): $File. $errorText" }
    } finally { $p.Dispose() }
}
function Remove-TestDirectory([string]$Path) {
    $resolved = (Resolve-Path -LiteralPath $Path).Path
    $tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
    if ((Split-Path $resolved) -ine $tempRoot -or (Split-Path $resolved -Leaf) -notmatch '^neon-(test|measure)-[0-9a-f]{32}$') {
        throw "Unexpected test directory: $resolved"
    }
    # WebView2 child processes can briefly hold profile files after the window closes.
    $deadline = [DateTime]::UtcNow.AddSeconds(60)
    while ($true) {
        try { Remove-Item -LiteralPath $resolved -Recurse -Force -ErrorAction Stop; break }
        catch [IO.IOException] { if ([DateTime]::UtcNow -ge $deadline) { throw } }
        catch [UnauthorizedAccessException] { if ([DateTime]::UtcNow -ge $deadline) { throw } }
        Start-Sleep -Milliseconds 500
    }
}

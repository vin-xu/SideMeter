param([string]$Project,[string]$UiOutput)
$ErrorActionPreference='Stop'
$catalog=Get-Content -Raw -Encoding UTF8 -LiteralPath (Join-Path $Project 'locales\catalog.json') | ConvertFrom-Json
$keys=@($catalog.psobject.Properties.Name | Sort-Object Length -Descending)
$pattern=($keys | ForEach-Object {[regex]::Escape($_)}) -join '|'
$matcher=[regex]::new($pattern,[Text.RegularExpressions.RegexOptions]::CultureInvariant)
$utf8=[Text.UTF8Encoding]::new($false)
# Only shipped source strings are expanded. Device names and saved profiles are runtime data.
foreach($file in Get-ChildItem -LiteralPath (Join-Path $Project 'ui') -File | Where-Object {$_.Extension -in '.html','.js'}) {
    $source=[IO.File]::ReadAllText($file.FullName)
    $missing=$matcher.Replace(($source -replace '(?m)^\s*//[^\r\n]*',''),'')
    if($missing -match '[\p{IsCJKUnifiedIdeographs}]'){throw "Missing translation in $($file.Name): $($Matches[0])"}
    $index=0
    foreach($language in 'en','ko','ja'){
        $dir=[IO.Directory]::CreateDirectory((Join-Path $UiOutput $language)).FullName
        $translated=$matcher.Replace($source,[Text.RegularExpressions.MatchEvaluator]{param($match) $catalog.psobject.Properties[$match.Value].Value[$index]})
        if($file.Extension -eq '.html'){$translated=$translated.Replace('lang="zh-CN"',('lang="'+$language+'"'))}
        [IO.File]::WriteAllText((Join-Path $dir $file.Name),$translated,$utf8)
        $index++
    }
}

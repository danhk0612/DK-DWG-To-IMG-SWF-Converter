param([Parameter(Mandatory)][string]$InstallDir, [Parameter(Mandatory)][int]$ParentId)
$ErrorActionPreference = 'Stop'
$package = Join-Path $PSScriptRoot 'package'
$backup = Join-Path $PSScriptRoot 'backup'
$exe = Join-Path $InstallDir 'DK-DWG-To-IMG-SWF-Converter.exe'
$mutexName = [Convert]::ToBase64String([Security.Cryptography.SHA256]::Create().ComputeHash(
    [Text.Encoding]::UTF8.GetBytes($InstallDir.ToUpperInvariant()))).Replace('/', '_')
$lock = New-Object Threading.Mutex($false, "Local\DwgUpdate-$mutexName")
$changed = New-Object 'Collections.Generic.List[string]'
try {
    $parent = Get-Process -Id $ParentId -ErrorAction SilentlyContinue
    if ($parent -and !$parent.WaitForExit(30000)) { throw '프로그램이 아직 실행 중입니다.' }
    try { $acquired = $lock.WaitOne(0) } catch [Threading.AbandonedMutexException] { $acquired = $true }
    if (!$acquired) { throw '같은 폴더에서 업데이트가 이미 진행 중입니다.' }
    if (Get-Process -Name 'DK-DWG-To-IMG-SWF-Converter' -ErrorAction SilentlyContinue | Where-Object { $_.Path -eq $exe }) {
        throw '같은 폴더에서 실행 중인 다른 변환기 창을 닫은 뒤 다시 시도하세요.'
    }
    foreach ($file in Get-ChildItem -LiteralPath $package -File -Recurse) {
        $relative = $file.FullName.Substring($package.Length + 1)
        $dest = Join-Path $InstallDir $relative
        $saved = Join-Path $backup $relative
        [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($dest)) | Out-Null
        if ([IO.File]::Exists($dest)) {
            [IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($saved)) | Out-Null
            [IO.File]::Copy($dest, $saved)
        }
        $changed.Add($relative)
        [IO.File]::Copy($file.FullName, $dest, $true)
    }
    Start-Process -FilePath $exe -WorkingDirectory $InstallDir -WindowStyle Normal
}
catch {
    $message = $_.Exception.Message
    $rollbackFailed = $false
    foreach ($relative in $changed) {
        $dest = Join-Path $InstallDir $relative
        $saved = Join-Path $backup $relative
        try {
            if ([IO.File]::Exists($saved)) { [IO.File]::Copy($saved, $dest, $true) }
            else { [IO.File]::Delete($dest) }
        } catch { $rollbackFailed = $true }
    }
    if ($rollbackFailed) { $message += "`n복구용 백업: $backup" }
    Add-Type -AssemblyName System.Windows.Forms
    [Windows.Forms.MessageBox]::Show($message, '업데이트 실패') | Out-Null
    exit 1
}
$tempRoot = [IO.Path]::GetFullPath([IO.Path]::GetTempPath()).TrimEnd('\')
if ((Split-Path $PSScriptRoot -Parent) -eq $tempRoot -and (Split-Path $PSScriptRoot -Leaf) -like 'DwgUpdate-*') {
    Remove-Item -LiteralPath $PSScriptRoot -Recurse -Force
}

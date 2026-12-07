param(
    [string]$Version = '1.10.9',
    [string]$VersionCode = '10109'
)

$ErrorActionPreference = 'Stop'
# 聚合剪辑 Android 外壳构建脚本（WebView 版）
# 用法：powershell -ExecutionPolicy Bypass -File build-apk.ps1 -Version 1.10.9

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$toolRoot = Join-Path (Split-Path -Parent $here) '.upload\android'
$sdk = Join-Path $toolRoot 'sdk'
$jdk = Join-Path $toolRoot 'jdk\jdk-17.0.21.1+2'
$buildTools = Join-Path $sdk 'build-tools\34.0.0'
$androidJar = Join-Path $sdk 'platforms\android-34\android.jar'
$keystore = Join-Path $toolRoot 'juhejianji-release.jks'

$src = Join-Path $here 'app\src\main'
$work = Join-Path $here 'build'
if (Test-Path $work) { Remove-Item -LiteralPath $work -Recurse -Force }
$resCompiled = Join-Path $work 'res.zip'
$gen = Join-Path $work 'gen'
$classes = Join-Path $work 'classes'
$dexOut = Join-Path $work 'dex'
$unsigned = Join-Path $work 'unsigned.apk'
$aligned = Join-Path $work 'aligned.apk'
$signed = Join-Path $work 'signed.apk'
New-Item -ItemType Directory -Force -Path $work, $gen, $classes, $dexOut | Out-Null

# 版本号写进清单，避免和官网、Windows 版对不上
$manifest = Get-Content -LiteralPath (Join-Path $src 'AndroidManifest.xml') -Raw
$manifest = $manifest -replace 'android:versionCode="\d+"', "android:versionCode=`"$VersionCode`""
$manifest = $manifest -replace 'android:versionName="[^"]+"', "android:versionName=`"$Version`""
$manifestPath = Join-Path $work 'AndroidManifest.xml'
Set-Content -LiteralPath $manifestPath -Value $manifest -Encoding utf8

Write-Host '[1/6] 编译资源'
& (Join-Path $buildTools 'aapt2.exe') compile --dir (Join-Path $src 'res') -o $resCompiled
if ($LASTEXITCODE -ne 0) { throw 'aapt2 compile 失败' }

Write-Host '[2/6] 链接资源包'
& (Join-Path $buildTools 'aapt2.exe') link -I $androidJar --manifest $manifestPath `
    -o $unsigned --java $gen --min-sdk-version 21 --target-sdk-version 34 $resCompiled
if ($LASTEXITCODE -ne 0) { throw 'aapt2 link 失败' }

Write-Host '[3/6] 编译 Java'
$javaFiles = @(Get-ChildItem -Path (Join-Path $src 'java') -Recurse -Filter '*.java' | Select-Object -ExpandProperty FullName)
$javaFiles += @(Get-ChildItem -Path $gen -Recurse -Filter '*.java' | Select-Object -ExpandProperty FullName)
& (Join-Path $jdk 'bin\javac.exe') -encoding UTF-8 --release 11 -classpath $androidJar -d $classes @javaFiles
if ($LASTEXITCODE -ne 0) { throw 'javac 失败' }

Write-Host '[4/6] 生成 dex'
$classFiles = @(Get-ChildItem -Path $classes -Recurse -Filter '*.class' | Select-Object -ExpandProperty FullName)
& (Join-Path $buildTools 'd8.bat') --min-api 21 --lib $androidJar --output $dexOut @classFiles
if ($LASTEXITCODE -ne 0) { throw 'd8 失败' }

Write-Host '[5/6] 打包并对齐'
Add-Type -AssemblyName System.IO.Compression.FileSystem
$zip = [System.IO.Compression.ZipFile]::Open($unsigned, 'Update')
$entry = $zip.CreateEntry('classes.dex', [System.IO.Compression.CompressionLevel]::Optimal)
$dexBytes = [System.IO.File]::ReadAllBytes((Join-Path $dexOut 'classes.dex'))
$stream = $entry.Open()
$stream.Write($dexBytes, 0, $dexBytes.Length)
$stream.Dispose()
$zip.Dispose()

& (Join-Path $buildTools 'zipalign.exe') -p -f 4 $unsigned $aligned
if ($LASTEXITCODE -ne 0) { throw 'zipalign 失败' }

Write-Host '[6/6] 签名'
& (Join-Path $buildTools 'apksigner.bat') sign --ks $keystore --ks-key-alias juhe `
    --ks-pass 'pass:juhejianji2026' --key-pass 'pass:juhejianji2026' `
    --out $signed $aligned
if ($LASTEXITCODE -ne 0) { throw 'apksigner 失败' }

$final = Join-Path (Split-Path -Parent $here) ("聚合剪辑-Android-V$Version.apk")
Copy-Item -LiteralPath $signed -Destination $final -Force
& (Join-Path $buildTools 'apksigner.bat') verify --print-certs $final | Select-Object -First 3
Get-Item -LiteralPath $final | Select-Object FullName, Length

# =========================================================================
# sign-upload.ps1 … Google Play に出す AAB に、アップロード鍵で署名する
# -------------------------------------------------------------------------
# - 先に Gradle で app\build\outputs\bundle\release\app-release.aab を作っておく。
# - アップロード鍵（C:\Users\nullg\.boardpia-android\upload.keystore）がなければ、最初に作る。
#   パスワードは keytool が聞いてくるので、自分で決めて入力する（このスクリプトには書かない）。
# - 鍵とパスワードは、なくすと二度とアップデートを出せなくなる（Play に再設定を頼むことはできる）。
#   パスワード管理アプリなどに保管し、鍵ファイルはリポジトリに入れない。
# - 署名した AAB は android\release\BoardPia-<versionName>.aab に置く。
# - 最後に鍵の SHA-256 の指紋を出す（assetlinks.json に載せる。Play 側の鍵の指紋も別に要る）。
# =========================================================================
$ErrorActionPreference = 'Stop'

# Unity に同梱の JDK の keytool と jarsigner を使う
$jdk = 'C:\Program Files\Unity\Hub\Editor\6000.5.8f1\Editor\Data\PlaybackEngines\AndroidPlayer\OpenJDK\bin'
$keytool = Join-Path $jdk 'keytool.exe'
$jarsigner = Join-Path $jdk 'jarsigner.exe'

$keyDir = 'C:\Users\nullg\.boardpia-android'
$keystore = Join-Path $keyDir 'upload.keystore'
$alias = 'boardpia-upload'

$here = Split-Path -Parent $MyInvocation.MyCommand.Path
$unsigned = Join-Path $here 'app\build\outputs\bundle\release\app-release.aab'
if (-not (Test-Path $unsigned)) { throw "AAB がありません: $unsigned （先に bundleRelease でビルドする）" }

# versionName を app\build.gradle から読み、出力するファイル名に使う
$gradle = Get-Content (Join-Path $here 'app\build.gradle') -Raw
$version = [regex]::Match($gradle, 'versionName "([^"]+)"').Groups[1].Value
$outDir = Join-Path $here 'release'
New-Item -ItemType Directory -Force $outDir | Out-Null
$signed = Join-Path $outDir "BoardPia-$version.aab"

# 1. アップロード鍵がなければ作る（RSA 2048 ビット、有効期間 10000 日 ≒ 27 年）
if (-not (Test-Path $keystore)) {
    Write-Host ''
    Write-Host '== アップロード鍵を作ります。パスワードを 2 回聞かれます（6 文字以上）。 ==' -ForegroundColor Yellow
    New-Item -ItemType Directory -Force $keyDir | Out-Null
    & $keytool -genkeypair -v -keystore $keystore -alias $alias -keyalg RSA -keysize 2048 -validity 10000 `
        -dname 'CN=BOARD PIA, O=BOARD PIA, C=JP'
    if ($LASTEXITCODE -ne 0) { throw '鍵を作れませんでした。' }
}

# 2. 署名前の AAB をコピーして、アップロード鍵で署名する
Copy-Item $unsigned $signed -Force
Write-Host ''
Write-Host '== AAB に署名します。鍵のパスワードを入力してください。 ==' -ForegroundColor Yellow
& $jarsigner -keystore $keystore -sigalg SHA256withRSA -digestalg SHA-256 $signed $alias
if ($LASTEXITCODE -ne 0) { throw '署名できませんでした。' }

# 3. 署名を確かめる
& $jarsigner -verify $signed | Select-Object -Last 1

# 4. 鍵の SHA-256 の指紋を出す（assetlinks.json 用）
Write-Host ''
Write-Host '== 鍵の指紋を出します。もう一度パスワードを入力してください。 ==' -ForegroundColor Yellow
# 出力をパイプでつなぐと keytool がパスワードを画面に表示してしまうので、そのまま実行する（SHA256: の行を見る）
& $keytool -list -v -keystore $keystore -alias $alias

Write-Host ''
Write-Host "できあがり: $signed" -ForegroundColor Green

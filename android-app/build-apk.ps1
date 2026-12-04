# Builds the Food Split Android app (APK) from the web app in ../docs.
# Needs Android Studio installed once (it brings Java and the Android SDK).
# Output: ..\FoodSplit.apk  -> copy it to the phone and open it to install.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

# Java + Android SDK that come with Android Studio
$studioJava = "$env:ProgramFiles\Android\Android Studio\jbr"
if (-not $env:JAVA_HOME -and (Test-Path $studioJava)) { $env:JAVA_HOME = $studioJava }
if (-not $env:ANDROID_HOME) { $env:ANDROID_HOME = "$env:LOCALAPPDATA\Android\Sdk" }
if (-not (Test-Path "$env:JAVA_HOME\bin\java.exe")) { throw "Java not found. Install Android Studio and open it once (it finishes setup)." }
if (-not (Test-Path $env:ANDROID_HOME)) { throw "Android SDK not found at $env:ANDROID_HOME. Open Android Studio once and finish its setup wizard." }
Set-Content android\local.properties ("sdk.dir=" + ($env:ANDROID_HOME -replace '\\', '\\\\'))

npm run sync
if ($LASTEXITCODE -ne 0) { throw "Copying the web app into the Android project failed" }

Push-Location android
.\gradlew.bat assembleDebug --console=plain
$code = $LASTEXITCODE
Pop-Location
if ($code -ne 0) { throw "Android build failed" }

$apk = "android\app\build\outputs\apk\debug\app-debug.apk"
Copy-Item $apk ..\FoodSplit.apk -Force
Write-Host "Built: $((Resolve-Path ..\FoodSplit.apk).Path)"

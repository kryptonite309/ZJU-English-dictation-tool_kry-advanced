param(
    [string]$OutputDirectory = "",
    [switch]$StabilityTests,
    [switch]$RegressionBuild,
    [switch]$IsolatedPreview
)

$ErrorActionPreference = "Stop"
$sourceDirectory = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutputDirectory) {
    $OutputDirectory = if (Test-Path (Join-Path $sourceDirectory 'data\book2')) { '.\_build' } else { '..\_build' }
}
$outputDirectoryPath = if ([System.IO.Path]::IsPathRooted($OutputDirectory)) {
    [System.IO.Path]::GetFullPath($OutputDirectory)
} else { [System.IO.Path]::GetFullPath((Join-Path $sourceDirectory $OutputDirectory)) }
$compiler = "$env:WINDIR\Microsoft.NET\Framework64\v4.0.30319\csc.exe"

if (-not (Test-Path -LiteralPath $compiler)) {
    throw "未找到 C# 编译器: $compiler"
}

$speechAssemblyFolder = "$env:WINDIR\Microsoft.NET\assembly\GAC_MSIL\System.Speech"
$speechAssembly = Get-ChildItem -LiteralPath $speechAssemblyFolder -Filter System.Speech.dll `
    -Recurse -File -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $speechAssembly) {
    throw "未找到 Windows .NET Framework 的 System.Speech.dll"
}

function Find-FrameworkAssembly([string]$name) {
    $assembly = Get-ChildItem -LiteralPath "$env:WINDIR\Microsoft.NET\assembly" `
        -Filter $name -Recurse -File -ErrorAction SilentlyContinue |
        Sort-Object FullName -Descending | Select-Object -First 1
    if (-not $assembly) { throw "未找到 Windows .NET Framework 组件: $name" }
    return $assembly.FullName
}

$windowsBase = Find-FrameworkAssembly "WindowsBase.dll"
$presentationCore = Find-FrameworkAssembly "PresentationCore.dll"
$presentationFramework = Find-FrameworkAssembly "PresentationFramework.dll"
$windowsFormsIntegration = Find-FrameworkAssembly "WindowsFormsIntegration.dll"
$systemXaml = Find-FrameworkAssembly "System.Xaml.dll"

New-Item -ItemType Directory -Force -Path $outputDirectoryPath | Out-Null

$outputFile = Join-Path $outputDirectoryPath "main.exe"
$target = @("/target:winexe")
if ($StabilityTests) {
    $outputFile = Join-Path $outputDirectoryPath "StabilityTests.exe"
    $target = @("/target:exe", "/main:EnglishDictationTool.StabilityTests",
        "$sourceDirectory\V134Tests.cs",
        "$sourceDirectory\tests\StabilityTests.cs",
        "$sourceDirectory\tests\VoicePackTests.cs",
        "$sourceDirectory\tests\FlowTests.cs",
        "$sourceDirectory\tests\FreePracticeRangeTests.cs",
        "$sourceDirectory\tests\FreeRetryTests.cs",
        "$sourceDirectory\tests\SpellingCoachTests.cs",
        "$sourceDirectory\tests\SmartReviewTests.cs",
        "$sourceDirectory\tests\WordbookStudioTests.cs",
        "$sourceDirectory\tests\BackupRecoveryTests.cs",
        "$sourceDirectory\tests\ArchiveTests.cs",
        "$sourceDirectory\tests\PhraseTests.cs")
}

if ($RegressionBuild) {
    if ($StabilityTests) { throw '请分别构建两种测试目标。' }
    $target += @("/define:REGRESSION",
        "$sourceDirectory\FavoriteFolderTests.cs",
        "$sourceDirectory\NotebookTests.cs",
        "$sourceDirectory\StudyTests.cs",
        "$sourceDirectory\V120Tests.cs",
        "$sourceDirectory\V131Tests.cs",
        "$sourceDirectory\V134Tests.cs",
        "$sourceDirectory\V135Tests.cs",
        "$sourceDirectory\V136Tests.cs",
        "$sourceDirectory\V137Tests.cs",
        "$sourceDirectory\V140Tests.cs")
}

if ($IsolatedPreview) {
    $target += "/define:ISOLATED_PREVIEW"
}

$voiceAssets = Join-Path $sourceDirectory 'android\app\src\main\assets'
$decoder = Join-Path $sourceDirectory 'third_party\Concentus'
$hash = (Get-FileHash -LiteralPath "$decoder\Concentus.dll" -Algorithm SHA256).Hash
if ($hash -ne 'B536A1E869D447147333864451C51CEAB4804957857DD97914751FBA32EBE0CC') {
    throw 'Concentus 1.1.7 校验失败。请重新获取项目中的解码库。'
}
$target += @(
    "$sourceDirectory\VoicePack.cs",
    "/resource:$voiceAssets\voices.kry,Kry.voices.kry",
    "/resource:$voiceAssets\voice-index.json,Kry.voice-index.json",
    "/resource:$decoder\Concentus.dll,Kry.Concentus.dll",
    "/resource:$decoder\LICENSE.txt,Kry.Concentus.LICENSE.txt",
    "/resource:$sourceDirectory\THIRD_PARTY_NOTICES.md,Kry.NOTICES.txt"
)

& $compiler `
    /nologo `
    /platform:x64 `
    /optimize+ `
    /win32manifest:"$sourceDirectory\app.manifest" `
    /win32icon:"$sourceDirectory\app.ico" `
    /out:"$outputFile" `
    /reference:System.dll `
    /reference:System.Xml.dll `
    /reference:System.Core.dll `
    /reference:System.Drawing.dll `
    /reference:System.IO.Compression.dll `
    /reference:System.IO.Compression.FileSystem.dll `
    /reference:"$($speechAssembly.FullName)" `
    /reference:System.Windows.Forms.dll `
    /reference:System.Web.Extensions.dll `
    /reference:"$windowsBase" `
    /reference:"$presentationCore" `
    /reference:"$presentationFramework" `
    /reference:"$windowsFormsIntegration" `
    /reference:"$systemXaml" `
    @target `
    "$sourceDirectory\AssemblyInfo.cs" `
    "$sourceDirectory\ProgressReview.cs" `
    "$sourceDirectory\LearningCenter.cs" `
    "$sourceDirectory\PracticeLaunch.cs" `
    "$sourceDirectory\FreePracticeRange.cs" `
    "$sourceDirectory\SpellingCoach.cs" `
    "$sourceDirectory\SmartReview.cs" `
    "$sourceDirectory\WordbookStudio.cs" `
    "$sourceDirectory\LearningGoals.cs" `
    "$sourceDirectory\RewardVisuals.cs" `
    "$sourceDirectory\MasteryBurst.cs" `
    "$sourceDirectory\MasteryRenderer.cs" `
    "$sourceDirectory\CompositionSurface.cs" `
    "$sourceDirectory\DirectInk.cs" `
    "$sourceDirectory\SlicedWord.cs" `
    "$sourceDirectory\PhraseAnswers.cs" `
    "$sourceDirectory\ProgressFiles.cs" `
    "$sourceDirectory\Main.cs" `
    "$sourceDirectory\ModernUI.cs" `
    "$sourceDirectory\HomeDashboard.cs" `
    "$sourceDirectory\OnboardingGuide.cs" `
    "$sourceDirectory\VideoBackground.cs" `
    "$sourceDirectory\NotebookStore.cs" `
    "$sourceDirectory\NotebookManagerForm.cs" `
    "$sourceDirectory\FavoriteForms.cs" `
    "$sourceDirectory\StudyStore.cs" `
    "$sourceDirectory\UiPalette.cs" `
    "$sourceDirectory\SettingsControls.cs" `
    "$sourceDirectory\QuestionControls.cs" `
    "$sourceDirectory\Appearance.cs" `
    "$sourceDirectory\AppearanceSettingsForm.cs" `
    "$sourceDirectory\StudyCalendar.cs" `
    "$sourceDirectory\StudyForms.cs" `
    "$sourceDirectory\BackupService.cs" `
    "$sourceDirectory\StudySettingsForm.cs" `
    "$sourceDirectory\Pronunciation.cs" `
    "$sourceDirectory\LearningSupport.cs" `
    "$sourceDirectory\PracticeStore.cs" `
    "$sourceDirectory\StatisticsForm.cs" `
    "$sourceDirectory\UpdateService.cs" `
    "$sourceDirectory\SessionFeedback.cs"

if ($LASTEXITCODE -ne 0) {
    throw "构建失败，退出代码: $LASTEXITCODE"
}

Get-Item -LiteralPath $outputFile

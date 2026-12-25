# 네트워크 계층만 복사해 사용자 씬과 프로젝트 설정을 변경하지 않고 Play Mode에서 검증합니다.
param([ValidateRange(0, 65535)][int]$ServerPort = 0)

$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/../..").Path
$project = Join-Path $root 'Temp/EdenNetworkPlayMode'
$network = Join-Path $root 'Assets/Scripts/Network'
$assets = Join-Path $project 'Assets'
if (!(Test-Path "$root/Assets/Packages/MemoryPack.Core.*")) {
    throw 'Unity에서 NuGetForUnity 패키지를 먼저 복원하세요.'
}

New-Item -ItemType Directory -Force -Path "$assets/Network", "$assets/PlayMode", "$project/ProjectSettings", "$project/Packages" | Out-Null
Copy-Item "$root/ProjectSettings/ProjectVersion.txt" "$project/ProjectSettings/" -Force
Copy-Item "$root/Assets/Packages/MemoryPack.*" "$assets/" -Recurse -Force
Copy-Item "$network/Core", "$network/Protocol", "$network/NetworkManager.cs", "$network/NetworkManager.Reconnect.cs", "$network/ServerConfig.cs", "$network/GamePacketHandler.cs",
    "$root/Assets/Scripts/Room/RoomClient.cs", "$root/Assets/Scripts/Player/PlayerProfile.cs",
    "$root/Assets/Scripts/Character/CharacterLook.cs" "$assets/Network/" -Recurse -Force
Copy-Item "$PSScriptRoot/Unity/*.cs" "$assets/PlayMode/" -Force
$framework = (Get-Content "$root/Packages/manifest.json" -Raw | ConvertFrom-Json).dependencies.'com.unity.test-framework'
@{dependencies = @{'com.unity.test-framework' = $framework}} | ConvertTo-Json | Set-Content "$project/Packages/manifest.json"
'{"name":"Eden.Network"}' | Set-Content "$assets/Network/Eden.Network.asmdef"
@{
    name = 'Eden.Network.PlayMode'
    references = @('Eden.Network', 'UnityEngine.TestRunner', 'UnityEditor.TestRunner')
    overrideReferences = $true
    precompiledReferences = @('nunit.framework.dll', 'MemoryPack.Core.dll')
    defineConstraints = @('UNITY_INCLUDE_TESTS')
} | ConvertTo-Json | Set-Content "$assets/PlayMode/Eden.Network.PlayMode.asmdef"

$previous = $env:EDEN_TEST_PORT
try {
    $env:EDEN_TEST_PORT = if ($ServerPort) { "$ServerPort" } else { $null }
    $report = Join-Path $project 'PlayMode.xml'
    unity test $project --mode PlayMode --output $report --timeout 200
    if ($LASTEXITCODE -ne 0) { throw "Unity 테스트 실패. $project/Logs/Editor.log 참조" }
    $run = ([xml](Get-Content -Raw $report)).'test-run'
    if ([int]$run.passed -lt 8 -or ($ServerPort -and ([int]$run.passed -lt 10 -or [int]$run.skipped -ne 0))) { throw "누락된 테스트 확인 필요. $report" }
} finally {
    $env:EDEN_TEST_PORT = $previous
}

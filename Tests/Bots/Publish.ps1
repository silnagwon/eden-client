[CmdletBinding()]
param(
    [string] $OutputDirectory = (Join-Path $PSScriptRoot '..\..\Builds\Bots')
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'EdenBots.csproj'
$publish = Join-Path $PSScriptRoot 'bin\Release\net10.0\win-x64\publish'
dotnet publish $project --configuration Release -p:ExhibitionBuild=true --output $publish
if ($LASTEXITCODE -ne 0) { throw "EdenBots publish failed ($LASTEXITCODE)." }

# Check the isolated executable before replacing the previous distribution.
$source = Join-Path $publish 'EdenBots.exe'
$reader = [System.IO.BinaryReader]::new([System.IO.File]::OpenRead($source))
try {
    $reader.BaseStream.Position = 0x3c
    $header = $reader.ReadInt32()
    $reader.BaseStream.Position = $header
    if ($reader.ReadUInt32() -ne 0x4550 -or $reader.ReadUInt16() -ne 0x8664) {
        throw 'Expected a Windows x64 executable.'
    }
    $reader.BaseStream.Position = $header + 24 + 68
    if ($reader.ReadUInt16() -ne 2) { throw 'Expected the Windows GUI subsystem.' }
} finally {
    $reader.Dispose()
}

$output = [System.IO.Directory]::CreateDirectory($OutputDirectory)
$destination = Join-Path $output.FullName 'EdenBots.exe'
Copy-Item -LiteralPath $source -Destination $destination -Force
Get-Item -LiteralPath $destination | Select-Object FullName, Length

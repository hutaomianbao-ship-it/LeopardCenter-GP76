[CmdletBinding()]
param()
$ErrorActionPreference='Stop'
& node (Join-Path $PSScriptRoot 'PackIcon.cjs')
if($LASTEXITCODE -ne 0){throw 'Icon build failed. Install @resvg/resvg-js 2.6.2 under build/blue first.'}

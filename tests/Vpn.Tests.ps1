param([Parameter(Mandatory=$true)][string]$ExePath)
$ErrorActionPreference='Stop'
# Keep the native stdin pipeline free of the UTF-8 BOM on Windows PowerShell runners.
$OutputEncoding=[Text.UTF8Encoding]::new($false)
[Console]::InputEncoding=$OutputEncoding
$root=Split-Path $PSScriptRoot
$folder=Join-Path $root ('build\vpn-tests-'+[Guid]::NewGuid().ToString('N'))
$lib=[Reflection.Assembly]::LoadFrom((Resolve-Path $ExePath))
$flags=[Reflection.BindingFlags]'Static,NonPublic'
$instance=[Reflection.BindingFlags]'Instance,NonPublic,Public'
$parse=$lib.GetType('ZapretDesktop.VpnImport').GetMethod('Parse',$flags)
$build=$lib.GetType('ZapretDesktop.VpnConfiguration').GetMethod('Build',$flags)
$runtime=$lib.GetType('ZapretDesktop.VpnCore')
$version=$runtime.GetField('Version',$flags).GetRawConstantValue()
$null=New-Item -ItemType Directory -Path "$folder\lists","$folder\vpn"
$exe=Join-Path $folder "vpn\sing-box-$version.exe"
$core=$runtime.GetConstructor($instance,$null,[type[]]@([string]),$null).Invoke([object[]]@([string]$folder))
$runtime.GetMethod('Extract',$instance).Invoke($core,$null)
$xray=$runtime.GetConstructor($instance,$null,[type[]]@([string],[bool]),$null).Invoke([object[]]@([string]$folder,$true))
$runtime.GetMethod('Extract',$instance).Invoke($xray,$null)
$helper=Join-Path "$folder\vpn" $runtime.GetField('XrayFile',$flags).GetRawConstantValue()
[IO.File]::WriteAllText("$folder\lists\list-vpn-user.txt","example.org")
[IO.File]::WriteAllText("$folder\lists\list-exclude-user.txt","direct.example.org")
$routes=$lib.GetType('ZapretDesktop.DomainRoutes').GetConstructors($instance)[0].Invoke([object[]]@([string]$folder))
$links=$lib.GetType('ZapretDesktop.FeatureTests').GetMethod('VpnLinks',$flags).Invoke($null,$null)
$sub=$parse.Invoke($null,@($links,'fixture',$null))
if ($sub.Nodes.Count -ne 8) { throw 'Missing server' }
foreach ($node in $sub.Nodes) {
    foreach ($all in @($true,$false)) {
        $json=$build.Invoke($null,@($node,$routes,$all))
        $json | & $exe check --disable-color -c stdin
        if ($LASTEXITCODE) { throw "Invalid configuration for $($node.Name)" }
    }
}
# Only run an empty core. No inbounds, TUN, DNS, interface detection or external requests.
$import=$lib.GetType('ZapretDesktop.VpnImport')
$link="vless://c4db71d2-8d3c-4cfd-aef4-3c33d96bc8af@edge.example:443?security=reality&type=xhttp&pbk=HhEBLCN3X9aA0Dkf73rA6g6J0SQHNdRNPk7HFfNMSWg&sid=abcd&fp=chrome&sni=edge.example&path=%2Fx&mode=auto#Reality"
$selected=$parse.Invoke($null,@($link,'fixture',$null)).Nodes[0]
$config=$import.GetMethod('XrayConfig',$flags).Invoke($null,@($selected,12543,'example'))
$config | & $helper run -test -config stdin:
if ($LASTEXITCODE) { throw 'XHTTP config rejected' }
$bridge=$import.GetMethod('Bridge',$flags).Invoke($null,@('fixture',12543,'example'))
$bridge.GetType().GetField('HelperPath',$instance).SetValue($bridge,[string]$helper)
$bridge.GetType().GetField('Endpoint',$instance).SetValue($bridge,'edge.example')
$build.Invoke($null,@($bridge,$routes,$true)) | & $exe check -c stdin
if ($LASTEXITCODE) { throw 'Bridge config rejected' }
try {
    $task=$runtime.GetMethod('Launch',$instance).Invoke($xray,@('fixture','{"log":{"loglevel":"warning"}}',[Threading.CancellationToken]::None))
    $task.GetAwaiter().GetResult()
    if (!$runtime.GetProperty('Running',$instance).GetValue($xray)) { throw 'Xray did not start' }
} finally { $xray.Dispose() }
Remove-Item -LiteralPath $helper
try {
    $task=$runtime.GetMethod('Launch',$instance).Invoke($core,@('fixture','{"log":{"level":"info"}}',[Threading.CancellationToken]::None))
    $task.GetAwaiter().GetResult()
    if (!$runtime.GetProperty('Running',$instance).GetValue($core)) { throw 'Core not running' }
} finally { $core.Dispose() }
if ($runtime.GetProperty('Running',$instance).GetValue($core)) { throw 'Core not stopped' }
Remove-Item -LiteralPath $exe
Write-Output "PASS $($sub.Nodes.Count*2) offline sing-box checks and empty process lifecycle"

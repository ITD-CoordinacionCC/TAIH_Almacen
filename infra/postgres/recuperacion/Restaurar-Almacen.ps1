[CmdletBinding(DefaultParameterSetName='Restaurar')]
param(
    [Parameter(Mandatory)][ValidateRange(1,65535)][int]$Puerto,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][string]$Respaldo,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][ValidatePattern('^[a-fA-F0-9]{64}$')][string]$Sha256,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][datetimeoffset]$Corte,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][datetimeoffset]$InicioIncidente,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][ValidateRange(0,2147483647)][int]$RpoSegundos,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][ValidateRange(1,2147483647)][int]$RtoSegundos,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][string]$ControlFolios,
    [Parameter(Mandatory,ParameterSetName='Restaurar')][ValidateNotNullOrEmpty()][string]$Incidente,
    [Parameter(Mandatory,ParameterSetName='Revisar')][ValidatePattern('^cu43_[a-f0-9]{32}$')][string]$BaseRecuperada,
    [Parameter(ParameterSetName='Revisar')][string]$Autoriza,
    [Parameter(ParameterSetName='Revisar')][string]$Acta
)
$ErrorActionPreference='Stop'
$conexion=@('-h','127.0.0.1','-p',$Puerto.ToString(),'-w')
$sql=@('-X','-q','-A','-t','-v','ON_ERROR_STOP=1')
$OutputEncoding=[Text.UTF8Encoding]::new($false)
$env:PGCLIENTENCODING='UTF8'
if ($PSCmdlet.ParameterSetName -eq 'Restaurar') {
    if ($Corte -gt $InicioIncidente -or $InicioIncidente -gt [datetimeoffset]::UtcNow) {
        throw 'Revisar las fechas de corte e incidente.'
    }
    $archivo=(Get-Item -LiteralPath $Respaldo).FullName
    if ((Get-FileHash -LiteralPath $archivo -Algorithm SHA256).Hash -ne $Sha256) {
        throw 'ESCALADA: hash incorrecto. Registrar el incidente y seleccionar otra copia verificada.'
    }
    $control=Get-Content -LiteralPath $ControlFolios -Raw -Encoding UTF8
    if (!$control -or !$control.TrimStart().StartsWith('[')) { throw 'El control debe ser un arreglo JSON.' }
    $null=ConvertFrom-Json -InputObject $control
    $BaseRecuperada='cu43_'+[guid]::NewGuid().ToString('N')
    $reloj=[Diagnostics.Stopwatch]::StartNew()
    & createdb @conexion --maintenance-db=postgres --template=template0 $BaseRecuperada
    if ($LASTEXITCODE) { throw 'No se pudo crear la base aislada.' }
    Write-Information "Base de ensayo: $BaseRecuperada" -InformationAction Continue
    & pg_restore @conexion --exit-on-error --single-transaction --no-owner -d $BaseRecuperada $archivo
    if ($LASTEXITCODE) { throw "ESCALADA: fallo de restauracion en $BaseRecuperada. Conservar el error y revisar otra copia." }
    $reloj.Stop()
    $env:CU43_CONTROL=$control
    $env:CU43_INCIDENTE=$Incidente
    $env:CU43_CORTE=$Corte.ToString('o')
    $env:CU43_INICIO=$InicioIncidente.ToString('o')
    $env:CU43_RPO=$RpoSegundos
    $env:CU43_RTO=$RtoSegundos
    $env:CU43_HASH=$Sha256
    $env:CU43_DURACION=$reloj.Elapsed.TotalSeconds.ToString('F3',[cultureinfo]::InvariantCulture)
    & psql @conexion @sql -d $BaseRecuperada -f (Join-Path $PSScriptRoot 'abrir_expediente.sql')
    if ($LASTEXITCODE) { throw "ESCALADA: no se pudo abrir el expediente en $BaseRecuperada." }
}
if ([string]::IsNullOrWhiteSpace($Autoriza) -ne [string]::IsNullOrWhiteSpace($Acta)) {
    throw 'Para autorizar, indicar responsable y referencia del acta.'
}
$env:CU43_AUTORIZA=if ($Autoriza) { $Autoriza.Trim() } else { '-' }
$env:CU43_ACTA=if ($Acta) { $Acta.Trim() } else { '-' }
$informe=& psql @conexion @sql -d $BaseRecuperada -f (Join-Path $PSScriptRoot 'revisar.sql')
if ($LASTEXITCODE) { throw "ESCALADA: fallo al verificar la base $BaseRecuperada." }
$informe
if (($informe | ConvertFrom-Json).estado -eq 'ESCALADA') {
    throw "Reapertura bloqueada. Consultar las diferencias en el expediente de $BaseRecuperada."
}

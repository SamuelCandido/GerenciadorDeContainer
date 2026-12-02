# Servidor de site estatico: entrega os arquivos da pasta www.
#
#   /            www\index.html, com {{CONTAINER}}, {{VISITAS}}, {{MENSAGEM}}
#                e {{HORA}} trocados pelos valores deste container
#   /invadir     tenta gravar em 3 lugares e mostra o que o kernel deixou
#   /estourar    aloca memoria ate o limite do -m (o kernel recusa e avisa)
#   /quebrar     derruba o servidor com codigo 1 (o --restart traz de volta)
#   /saude       "ok NOME"
#   /qualquer.x  o arquivo www\qualquer.x

$ErrorActionPreference = 'Stop'
$porta    = [int]$env:PORT
$nome     = if ($env:HOSTNAME) { $env:HOSTNAME } else { 'site' }
$mensagem = if ($env:MENSAGEM) { $env:MENSAGEM } else { '' }
$raiz     = Join-Path (Get-Location) 'www'
$contador = Join-Path (Get-Location) 'visitas.txt'

function Hora { (Get-Date).ToString('HH:mm:ss') }
function Html([string]$texto) { [System.Net.WebUtility]::HtmlEncode($texto) }

# O contador fica no rootfs do container: sobrevive a stop/start,
# some no rm, e cada replica tem o seu.
function Contar-Visita {
    $n = 0
    if (Test-Path $contador) { $n = [int](Get-Content $contador -Raw) }
    $n++
    Set-Content $contador $n
    return $n
}

function Tipo([string]$arquivo) {
    switch ([System.IO.Path]::GetExtension($arquivo).ToLowerInvariant()) {
        '.html' { 'text/html; charset=utf-8' }
        '.css'  { 'text/css; charset=utf-8' }
        '.js'   { 'text/javascript; charset=utf-8' }
        '.txt'  { 'text/plain; charset=utf-8' }
        '.svg'  { 'image/svg+xml' }
        '.png'  { 'image/png' }
        '.jpg'  { 'image/jpeg' }
        '.ico'  { 'image/x-icon' }
        default { 'application/octet-stream' }
    }
}

function Pagina([string]$titulo, [string]$corpo) {
    $texto = "<!doctype html><html lang=`"pt-br`"><head><meta charset=`"utf-8`"><title>$titulo</title>" +
        '<style>body{font-family:Segoe UI,sans-serif;margin:2rem;max-width:46rem}td,th{padding:.4rem .8rem;border-bottom:1px solid #ddd;text-align:left}' +
        '.ok{color:#067647;font-weight:600}.nao{color:#b42318;font-weight:600}</style></head><body>' +
        $corpo + '<p><a href="/">voltar</a></p></body></html>'
    # A virgula impede o PowerShell de desmontar o byte[] em itens soltos.
    return , [System.Text.Encoding]::UTF8.GetBytes($texto)
}

function Tentar-Gravar([string]$caminho) {
    try {
        Set-Content -Path $caminho -Value "gravado por $nome"
        Remove-Item $caminho
        return '<span class="ok">conseguiu</span>'
    }
    catch {
        return '<span class="nao">negado pelo kernel</span>'
    }
}

function Invadir {
    $linhas = @(
        @('O proprio rootfs do container', (Join-Path (Get-Location) 'teste.txt')),
        @('A pasta www (volume :ro, se montada)', (Join-Path $raiz 'invasao.html')),
        @('Fora do container: C:\Users\Public', 'C:\Users\Public\minidocker-invasao.txt')
    ) | ForEach-Object { "<tr><td>$($_[0])</td><td><code>$(Html $_[1])</code></td><td>$(Tentar-Gravar $_[1])</td></tr>" }
    Write-Host "[$(Hora)] teste de confinamento executado"
    Pagina 'Confinamento' ("<h1>Onde o container $(Html $nome) consegue gravar?</h1>" +
        '<table><tr><th>Lugar</th><th>Caminho</th><th>Resultado</th></tr>' + ($linhas -join '') + '</table>' +
        '<p>O container roda com integridade <b>baixa</b>: so grava no proprio rootfs e nos volumes gravaveis. ' +
        'Com <code>--privileged</code> as tres linhas conseguem.</p>')
}

function Estourar {
    $blocos = New-Object System.Collections.ArrayList
    try {
        for ($i = 0; $i -lt 128; $i++) { [void]$blocos.Add([byte[]]::new(16MB)) }
        $texto = "Alocou $($blocos.Count * 16) MB sem ser barrado. Rode com -m 256m para ver o limite."
    }
    catch {
        $texto = "O kernel recusou a alocacao depois de $($blocos.Count * 16) MB. Veja: minidocker events --erros"
    }
    $blocos.Clear(); $blocos = $null
    [System.GC]::Collect()
    Write-Host "[$(Hora)] estourar: $texto"
    Pagina 'Limite de memoria' "<h1>Limite de memoria</h1><p>$(Html $texto)</p>"
}

function Responder($fluxo, [int]$status, [string]$tipo, [byte[]]$corpo) {
    $texto = @{ 200 = 'OK'; 404 = 'Not Found'; 500 = 'Internal Server Error' }[$status]
    $cabecalho = "HTTP/1.1 $status $texto`r`nContent-Type: $tipo`r`nContent-Length: $($corpo.Length)`r`nCache-Control: no-store`r`nConnection: close`r`n`r`n"
    $inicio = [System.Text.Encoding]::ASCII.GetBytes($cabecalho)
    $fluxo.Write($inicio, 0, $inicio.Length)
    $fluxo.Write($corpo, 0, $corpo.Length)
    $fluxo.Flush()
}

function Arquivo([string]$caminho) {
    if ($caminho -eq '/') { $caminho = '/index.html' }
    $relativo = [System.Uri]::UnescapeDataString($caminho.TrimStart('/')).Replace('/', '\')
    $completo = [System.IO.Path]::GetFullPath((Join-Path $raiz $relativo))
    # Nada de ..\ para sair da pasta www.
    if (-not $completo.StartsWith($raiz + '\', [System.StringComparison]::OrdinalIgnoreCase) -or
        -not (Test-Path $completo -PathType Leaf)) {
        return $null
    }

    if ($completo.EndsWith('.html', [System.StringComparison]::OrdinalIgnoreCase)) {
        $html = [System.IO.File]::ReadAllText($completo)
        if ($html.Contains('{{VISITAS}}')) { $html = $html.Replace('{{VISITAS}}', [string](Contar-Visita)) }
        $html = $html.Replace('{{CONTAINER}}', (Html $nome)).Replace('{{MENSAGEM}}', (Html $mensagem)).Replace('{{HORA}}', (Hora))
        return @{ Tipo = (Tipo $completo); Corpo = [System.Text.Encoding]::UTF8.GetBytes($html) }
    }
    return @{ Tipo = (Tipo $completo); Corpo = [System.IO.File]::ReadAllBytes($completo) }
}

if (-not (Test-Path $raiz)) {
    Write-Host "ERRO: a pasta www nao existe em $(Get-Location)"
    exit 2
}

$ouvinte = [System.Net.Sockets.TcpListener]::new([System.Net.IPAddress]::Loopback, $porta)
$ouvinte.Start()
Write-Host "[$(Hora)] $nome servindo $raiz em 127.0.0.1:$porta"

$pendentes = [System.Collections.Generic.List[System.Net.Sockets.TcpClient]]::new()
function Proximo-Cliente {
    while ($true) {
        $leitura = [System.Collections.ArrayList]::new()
        [void]$leitura.Add($ouvinte.Server)
        foreach ($p in $pendentes) { [void]$leitura.Add($p.Client) }

        # Navegadores abrem conexoes especulativas sem enviar bytes de imediato;
        # Select evita travar ReadLine em uma conexao ociosa enquanto outra espera.
        [System.Net.Sockets.Socket]::Select($leitura, $null, $null, 500000)

        while ($ouvinte.Pending()) {
            if ($pendentes.Count -ge 32) {
                $pendentes[0].Close()
                $pendentes.RemoveAt(0)
            }
            $pendentes.Add($ouvinte.AcceptTcpClient())
        }

        for ($i = $pendentes.Count - 1; $i -ge 0; $i--) {
            $c = $pendentes[$i]
            if (-not $leitura.Contains($c.Client)) { continue }
            $pendentes.RemoveAt($i)
            if ($c.Available -gt 0) {
                $c.ReceiveTimeout = 2000
                return $c
            }
            $c.Close()
        }
    }
}

$sair = $false
while (-not $sair) {
    $cliente = Proximo-Cliente
    try {
        $fluxo = $cliente.GetStream()
        $leitor = [System.IO.StreamReader]::new($fluxo, [System.Text.Encoding]::ASCII, $false, 4096, $true)
        $pedido = $leitor.ReadLine()
        if (-not $pedido) { continue }
        while ($true) { $cab = $leitor.ReadLine(); if ([string]::IsNullOrEmpty($cab)) { break } }

        $caminho = (($pedido -split ' ')[1] -split '\?')[0]
        $status = 200
        switch ($caminho) {
            '/saude'    { Responder $fluxo 200 'text/plain; charset=utf-8' ([System.Text.Encoding]::UTF8.GetBytes("ok $nome")) }
            '/invadir'  { Responder $fluxo 200 'text/html; charset=utf-8' (Invadir) }
            '/estourar' { Responder $fluxo 200 'text/html; charset=utf-8' (Estourar) }
            '/quebrar'  {
                Responder $fluxo 200 'text/html; charset=utf-8' (Pagina 'Caiu' ('<meta http-equiv="refresh" content="4;url=/">' +
                    "<h1>$(Html $nome) caiu com codigo 1</h1><p>Se o container tiver <code>--restart</code>, volta sozinho em instantes. " +
                    'Esta pagina recarrega em 4 s.</p>'))
                $sair = $true
            }
            default {
                $resposta = Arquivo $caminho
                if ($resposta) { Responder $fluxo 200 $resposta.Tipo $resposta.Corpo }
                else { $status = 404; Responder $fluxo 404 'text/plain; charset=utf-8' ([System.Text.Encoding]::UTF8.GetBytes('nao encontrado')) }
            }
        }
        Write-Host "[$(Hora)] $pedido -> $status"
    }
    catch {
        Write-Host "[$(Hora)] ERRO ao atender: $($_.Exception.Message)"
        try { Responder $fluxo 500 'text/plain' ([System.Text.Encoding]::ASCII.GetBytes('erro interno')) } catch { }
    }
    finally {
        $cliente.Close()
    }
}

Write-Host "[$(Hora)] /quebrar pedido: saindo com codigo 1"
foreach ($p in $pendentes) { $p.Close() }
$ouvinte.Stop()
exit 1

# Exemplo `site`: as novidades da v3.0 num site de uma página

Um site estático: o HTML fica em [`app/www/index.html`](app/www/index.html) e um servidor mínimo ([`servidor.ps1`](app/servidor.ps1)) o entrega. A ideia é **editar o HTML durante a apresentação** e ver quem muda e quem não muda.

```text
exemplos\site\
    minicompose.ini        sobe o site de dois jeitos, lado a lado
    app\                   a pasta que vira a imagem (sem MiniDockerfile)
        site.bat           o unico .bat: vira o comando padrao
        servidor.ps1       servidor HTTP
        www\index.html     <- o arquivo que voce edita
```

| Passo | Mostra | Novidade da v3.0 |
|---|---|---|
| [1](#1-a-pasta-vira-a-imagem) | `build` sem arquivo de configuração | Imagem sem configuração |
| [2](#2-imagem-x-volume-edite-o-html) | Editar o HTML muda um container e não o outro | Sistema de imagens + volumes + `-p` |
| [3](#3-versões-de-imagem) | `site:v1` e `site:v2` rodando ao mesmo tempo | Imagens com tag |
| [4](#4-réplicas) | 3 cópias, cada uma com seu nome e seu contador | `--replicas`, `scale`, `logs` intercalado |
| [5](#5-confinamento) | O container não grava fora da própria pasta | Integridade baixa, `:ro`, `--privileged` |
| [6](#6-o-kernel-avisa-os-erros) | Derrubar e estourar memória | `--restart`, porta de conclusão, `events` |
| [7](#7-tudo-com-um-comando-compose) | Os dois sites com um comando | `compose` |

Preparação, na raiz do repositório, num `cmd`:

```bat
dotnet build
doskey minidocker=src\MiniDocker.Cli\bin\Debug\net10.0\MiniDocker.Cli.exe $*
```

> **Sem tempo?** Vá direto ao [passo 7](#7-tudo-com-um-comando-compose): o `compose up` sobe os dois sites e os passos 2, 5 e 6 funcionam neles pelos botões da página.

## 1. A pasta vira a imagem

```bat
minidocker build -t site exemplos\site\app
```

```text
Sem MiniDockerfile: a pasta inteira vira a imagem.
Passo 1/3 : FROM scratch
Passo 2/3 : COPY . .
Passo 3/3 : CMD site.bat
Imagem 3f9a... construida como site:latest
Comando padrao: site.bat
```

**O que explicar:** imagem = **uma cópia da pasta + o comando padrão**. Não escrevemos nenhum arquivo de configuração: o único `.bat` da pasta virou o `CMD`.

## 2. Imagem x volume: edite o HTML

Dois containers da **mesma imagem**:

```bat
:: congelado: usa o HTML que foi copiado para dentro da imagem no build
minidocker run -d --name congelado -p 8081:80 -e MENSAGEM="Copia da imagem" site

:: ao vivo: a pasta www do host e montada por cima (volume so leitura)
minidocker run -d --name vivo -p 8080:80 -v %CD%\exemplos\site\app\www:www:ro -e MENSAGEM="Pasta do host" site

minidocker ps
start http://localhost:8080
start http://localhost:8081
```

As duas abas mostram **Versão 1**. Agora abra `exemplos\site\app\www\index.html`, troque `<h1>Versão 1</h1>` por `<h1>Versão 2</h1>` e `--cor: #2563eb` por `--cor: #dc2626`, salve e **recarregue as duas abas**:

| Aba | Mudou? | Por quê |
|---|---|---|
| `localhost:8080` (vivo) | **Sim**, na hora | O `www` dele é uma junction para a pasta do host: ele lê o arquivo que você acabou de salvar |
| `localhost:8081` (congelado) | **Não** | O `www` dele é a cópia feita no `build`. A imagem é um molde só-leitura: mudar a pasta de origem não muda a imagem nem os containers já criados |

**O que explicar:**

- `-p 8081:80`: o programa escuta numa porta interna sorteada (`%PORT%`), e o proxy do MiniDocker publica a 8081 do host. Veja com `minidocker port vivo`.
- O cartão **visitas** é um arquivo `visitas.txt` gravado no rootfs de cada container: cada um tem o seu. `minidocker restart congelado` mantém o número; `rm` + `run` volta a 1.
- O cartão **container** vem de `%HOSTNAME%`, que o MiniDocker define com o nome do container.

Para o congelado mudar, é preciso **construir uma imagem nova** — o passo seguinte.

## 3. Versões de imagem

Com o HTML já na "Versão 2":

```bat
minidocker build -t site:v2 exemplos\site\app
minidocker run -d --name novo -p 8082:80 site:v2
minidocker images
start http://localhost:8082
```

Agora há três abas: `8081` com a v1 (imagem antiga), `8082` com a v2 (imagem nova) e `8080` acompanhando a pasta. **O que explicar:** é assim que o Docker faz deploy — muda o código, constrói uma imagem nova, troca o container. A imagem antiga continua existindo para voltar atrás (rollback).

Limpe antes de seguir: `minidocker rm -f vivo congelado novo`.

## 4. Réplicas

```bat
minidocker run -d --replicas 3 --name web -p 80 site
minidocker ps
```

```text
CONTAINER ID   IMAGEM        COMANDO      CRIADO   STATUS               PORTAS                  NOME
4a1c...        site:latest   "site.bat"   ha 2 s   Executando ha 2 s    127.0.0.1:51001->80     web-1
9b2d...        site:latest   "site.bat"   ha 2 s   Executando ha 2 s    127.0.0.1:51007->80     web-2
c3e5...        site:latest   "site.bat"   ha 2 s   Executando ha 2 s    127.0.0.1:51013->80     web-3
```

Abra as três portas: cada página mostra o próprio nome (`web-1`, `web-2`, `web-3`) e o próprio contador de visitas.

```bat
minidocker scale web=5        :: + web-4, web-5
minidocker scale web=2        :: - web-5, web-4, web-3
minidocker logs -f -t web     :: os acessos das replicas numa saida so, por horario
```

**O que explicar:** cada réplica é um container completo — Job Object, rootfs e log próprios. Réplicas não dividem uma porta fixa (não há balanceador), por isso `-p 80`: cada uma ganha uma porta sorteada.

Limpe: `minidocker scale web=0` ou `minidocker rm -f web-1 web-2`.

## 5. Confinamento

```bat
minidocker run -d --name vivo -p 8080:80 -v %CD%\exemplos\site\app\www:www:ro site
start http://localhost:8080/invadir
```

| Lugar | Resultado |
|---|---|
| O próprio rootfs do container | conseguiu |
| A pasta `www` (volume `:ro`) | **negado pelo kernel** |
| `C:\Users\Public` | **negado pelo kernel** |

```bat
minidocker rm -f vivo
minidocker run -d --name vivo --privileged -p 8080:80 site
start http://localhost:8080/invadir      :: agora as tres linhas conseguem
minidocker rm -f vivo
```

**O que explicar:** o container roda com **integridade baixa**, como uma aba de navegador. Só o rootfs e os volumes graváveis são rotulados Low; o resto do disco é Medium, e a regra *no-write-up* do kernel nega a escrita — mesmo que a ACL do usuário permita. `--privileged` roda em Medium e desliga a regra. O teste apaga o que conseguiu gravar.

## 6. O kernel avisa os erros

```bat
minidocker run -d --name vivo -p 8080:80 -m 256m --restart on-failure:3 site
start http://localhost:8080
```

- **Derrubar o servidor:** o botão sai com código 1. Em ~1 s o container volta sozinho; a página recarrega e mostra o contador de visitas **mantido** (mesmo rootfs). `minidocker ps` mostra o número de reinícios.
- **Estourar a memória:** o botão aloca blocos de 16 MB. No limite de 256 MB o kernel recusa a alocação e a página diz quanto conseguiu.

```bat
minidocker events --erros         :: falhou (codigo 1), limite de memoria atingido
minidocker logs vivo              :: [minidocker] kernel: limite de memoria atingido...
minidocker rm -f vivo
```

**O que explicar:** o Job Object está ligado a uma **porta de conclusão de E/S**; o kernel posta nela quando um processo termina com falha ou passa do limite, e o dono do container registra sem ficar consultando. O `--restart` sobe o processo de novo **no mesmo Job Object**, com espera crescente.

## 7. Tudo com um comando: compose

O [`minicompose.ini`](minicompose.ini) descreve os dois containers do passo 2 (com limite de memória e restart):

```bat
cd exemplos\site
minidocker compose up
start http://localhost:8080
start http://localhost:8081
```

```text
[vivo] construindo a imagem site de ...\exemplos\site\app
[vivo] 1 container(s) criado(s)
[congelado] 1 container(s) criado(s)
```

Edite `app\www\index.html` e recarregue: só a `8080` muda. Use os botões da página para os testes dos passos 5 e 6.

```bat
minidocker compose ps
minidocker compose logs -f        :: vivo-1 e congelado-1 numa saida so
minidocker compose down
```

**O que explicar:** `compose up` faz o `build`, cria os containers na ordem do `depende` e sobe tudo. O congelado só pega a versão nova do HTML depois de `compose down` + `compose up`, que reconstrói a imagem e recria o container — é a mesma lição do passo 2.

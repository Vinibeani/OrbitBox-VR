# Arquitetura

```
 Windows                                                Android
 ┌───────────────────────────────┐                      ┌──────────────────────────────────┐
 │ OrbitBoxVR.exe                │  adb: abrir o app,   │ HomeActivity  (início, ajustes)  │
 │  MainWindow ► Engine          │  centralizar,        │ PcReceiver    (ajustes pelo PC)  │
 │ ALVR Dashboard.exe (auxiliar) │  ajustes             │ VrActivity    (VR, ciclo de vida)│
 └──────┬────────────────────────┘ ───────────────────► │      │ JNI                       │
        │ HTTP/WebSocket 127.0.0.1:8082                 │ vr_main.cpp                      │
 ┌──────▼────────────────────────┐                      │  sensores ► filtro ► origem      │
 │ SteamVR (vrserver.exe)        │  cabo: TCP via adb   │  vídeo ► decodificador ► lentes  │
 │  driver_alvr_server.dll       │  Wi-Fi: TCP/UDP      │  libalvr_client_core.so (Rust)   │
 │  servidor de vídeo            │ ◄══════════════════► │  cliente de vídeo                │
 └───────────────────────────────┘   9943, 9944         └──────────────────────────────────┘
```

## Componentes

| Parte | Onde | Papel |
|---|---|---|
| Driver SteamVR | pacote conferido na compilação | Captura, codifica (NVENC) e envia. Não é modificado; a compilação confere o hash |
| Programa | `windows/Engine.cs`, `Services.cs`, `Core.cs` | Conexão, SteamVR, ADB, atalhos e ajustes. Sem nada de interface |
| Interface | `windows/MainWindow.cs`, `Orbit.cs`, `Look.cs`, `Theme.xaml` | WPF. C# com o compilador que já vem no Windows |
| Instalador | `windows/Setup.cs` | Instala por usuário em `%LOCALAPPDATA%\Programs\OrbitBoxVR` |
| Aplicativo | `android/app/src/main/java/orbitbox/vr/` | Telas, ajustes e ciclo de vida |
| Cliente nativo | `android/app/src/main/cpp/` | Sensores, origem, renderização |
| Cliente de vídeo | submódulo `android/ALVR` + `patches/alvr-20.14.1.patch` | Rede, decodificação, desenho do vídeo |

Nomes que não podem mudar: `driver_alvr_server.dll`, o driver `alvr_server` do SteamVR, `session.json` e
`ALVR Dashboard.exe`. Renomeá-los quebraria a ligação com o SteamVR.

## Decisões

**Registro no SteamVR.** O driver entra em `openvrpaths.vrpath` quando o programa abre o SteamVR e sai quando o SteamVR
fecha. Com ele na lista, a Steam o carrega de 3 a 5 s depois do fechamento e cai. Não pode sair antes: os
jogos procuram o visor na mesma lista. Se a janela for fechada com o SteamVR aberto, `OrbitBoxVR.exe --after-steamvr`
espera e faz o mesmo. Isso pode sair quando o driver for corrigido.

**O auxiliar `ALVR Dashboard.exe`.** Na primeira conexão o driver muda sua configuração e precisa reiniciar o SteamVR.
Ele só faz isso se um processo com esse nome estiver na pasta do driver. O auxiliar não mostra nada e termina junto com
o `OrbitBoxVR.exe`.

**O celular só entra depois que o visor está pronto.** O servidor de vídeo cai se um cliente conecta antes disso.
O programa abre o SteamVR sem clientes, espera o visor e só então libera o celular.

**Ajustes do celular pelo PC.** O programa chama `am broadcast -n orbitbox.vr/.PcReceiver --es cmd get|set|calibrate`.
O receptor exige a permissão `DUMP`, que só o shell do ADB tem, e ignora valores desconhecidos ou fora da faixa. A
resposta é sempre o conjunto completo de ajustes. Só funciona pelo cabo.

**Como o celular encontra o PC.** Com o Wi-Fi escolhido, o programa envia a cada 2 segundos, na porta UDP 9950 da rede
local, `OrbitBoxVR 1 <nome do computador>`. O app só mostra o nome; a conexão continua sendo feita pelo cliente de vídeo, com
confirmação no PC.

**Uma só origem da visão.** Só o celular decide onde é "para a frente" (`recenter_origin.h`). O
recentramento do servidor fica desligado. Cada pose leva um horário e cada centralização vale a partir de um
horário, então um quadro desenhado antes do comando é reprojetado com a origem antiga. Sem isso a imagem
saltaria uma vez.

**Caminho do comando de centralizar.**

1. Com o celular no cabo: `adb shell am broadcast`. Resposta na hora.
2. Sem cabo: o servidor oficial só repassa ao cliente uma opção em tempo real, a de passthrough, que um
   celular no visor não usa. O programa grava nela `id × 4 + modo`; o patch do cliente lê. A confirmação
   volta como linha de log `OBX_RECENTER_ACK id=… ok=…`. O servidor envia essa opção uma vez por segundo,
   portanto **por Wi-Fi o comando leva até cerca de 1 s**.

O número da operação só cresce; respostas antigas são ignoradas. O primeiro valor após conectar serve só de
referência, para uma reconexão não repetir um comando.

**Cabo ou Wi-Fi, nunca os dois.** Enquanto existe a entrada `client.wired`, o servidor não procura no Wi-Fi. O
programa cria ou remove essa entrada conforme a escolha.

**Predição.** O cliente envia pose e velocidade angular do instante atual, e o servidor prevê até o momento
da exibição. O cliente não prevê de novo. No desenho, o quadro é corrigido pela diferença entre a pose em que
foi feito e a prevista para dois períodos de tela à frente. Esse valor é uma estimativa do `GLSurfaceView`.

**Filtro de orientação.** Mahony com giroscópio a 200 Hz e acelerômetro. O viés é medido quando a cabeça fica
parada cerca de meio segundo. A suavização e a correção de desvio têm três níveis cada; o padrão é não suavizar. Sem magnetômetro: perto de alto-falante, volante com motor e ímã do visor ele
atrapalha mais do que ajuda.

## Rede e segurança

| Porta | Uso | Quem alcança |
|---|---|---|
| 8082 TCP | Comandos do programa ao servidor | O servidor escuta em todas as interfaces e só exige o cabeçalho `X-ALVR`, sem senha. **Liberar na rede local** cria também um **bloqueio** de entrada nessa porta. Sem essa etapa, quem aceitar o aviso do Windows para `vrserver.exe` a deixa ao alcance da rede |
| 9943, 9944 TCP | Controle e vídeo pelo cabo | Só `127.0.0.1`, via adb |
| 9950 UDP | Nome do computador, só no Wi-Fi | O PC envia e não escuta |
| 9943, 9944, 5353 UDP | Wi-Fi | Só com a regra opcional: rede local, perfil privado, só `vrserver.exe` |

- No Wi-Fi, um celular desconhecido só recebe vídeo depois da confirmação no PC.
- O tráfego na rede local não é cifrado. Use Wi-Fi apenas em rede confiável.
- O app não envia telemetria nem relatório de falhas. Os registros ficam no aparelho.
- **Atualização.** Ao abrir e a cada 6 horas, o programa pergunta ao GitHub (`/releases/latest`) qual é a última versão
  publicada; nada além do nome do programa vai no pedido. Só instala com um clique, só baixa deste repositório por HTTPS
  e só executa o instalador se o SHA-256 for o que o GitHub informa. Isso protege contra arquivo trocado ou incompleto
  no caminho, não contra alguém com acesso à conta que publica.
- O programa nunca liga a depuração USB. O ADB só é baixado do Google, depois de perguntar.

# Resultados dos testes

Versão 1.0.0, em 19/12/2026, no Windows 11 x64 com i5-14400F, RTX 4060 Ti e SteamVR 2.19.7.

**A transmissão foi testada em um celular, pelo cabo, mas ninguém avaliou a imagem dentro do visor.** Onde está escrito
"celular simulado", é um programa que usa o cliente de vídeo real no mesmo computador: envia poses e recebe o vídeo, sem
mostrá-lo. O que falta está em [PHYSICAL-TESTS.md](PHYSICAL-TESTS.md).

## O que passou

| Teste | Resultado | O que prova |
|---|---|---|
| Nativo: filtro, origem, comandos, perfil do visor (`tests/native`) | 488 verificações, 0 falhas | Centralizar em 0, ±90 e 180 graus; os três níveis de suavização e de correção; nenhum nível perde parte de um giro |
| Android: lentes, calibração, ajustes vindos do PC, histórico | 7 testes, 0 falhas | Valores fora da faixa são ignorados; só o anúncio do OrbitBox VR é aceito |
| `spotlessCheck`, `lintRelease`, `assembleRelease` | Sucesso, 0 erros | O APK compila |
| Programa sozinho (`OrbitBox.Tests.exe`) | 85 verificações, 0 falhas | Ajustes, registro do driver, instalação, volta de versão, escolha e conferência da atualização |
| Programa com servidor e cliente de vídeo reais | 172 verificações, 0 falhas | Wi-Fi, troca para o cabo sem reiniciar, queda, reconexão e 20 centralizações |
| Instalador real em pasta temporária (`test-installer.ps1`) | 15 verificações, 0 falhas | Instala, atualiza, se atualiza sozinho e reabre, volta versão, recusa com o programa aberto, abre o auxiliar, remove só o próprio driver |
| Atualização pela janela, com um servidor local no lugar do GitHub | Passou | Sem lançamento não oferece nada; oferece a 1.0.1 ao abrir; recusa arquivo com SHA-256 errado; baixa, instala, reabre e mantém os ajustes |

## SteamVR de verdade, celular simulado

O pacote foi ligado ao SteamVR e operado pela janela do programa.

| Caso | Resultado |
|---|---|
| Primeira conexão, sem nenhum ajuste guardado | O SteamVR reiniciou sozinho uma vez e o vídeo chegou cerca de 15 s depois do clique |
| Vídeo do NVENC em H.264 | 1184 x 1056 por olho, 60 Hz, mais de 1700 quadros seguidos |
| Centralizar pelo botão, pela rede | Confirmado em 101 ms. Com o servidor de teste a mediana foi de 1001 ms |
| Fechar o celular e abrir de novo | Reconectou sozinho |
| Encerrar SteamVR e fechar o programa | Nenhum processo ficou aberto |

Os 16 ms de atraso nas imagens da documentação são do celular simulado, no mesmo computador. **Não valem como
desempenho real**: faltam a rede, o decodificador e a tela do celular.

## Em um celular de verdade

POCO X5 Pro 5G (22101320G), Android 14, pelo cabo, com os mesmos comandos que o programa do Windows envia.

| Caso | Resultado |
|---|---|
| Instalar o APK e abrir a tela inicial | Instalou; a tela abriu em cerca de 0,6 s |
| Entrar em VR pelo comando do PC | Abre com o app fechado, aberto pelo ícone ou aberto pelo PC; repetir o comando mantém o VR |
| Entrar em VR sem QR de visor lido | Não fecha mais. Era a falha vista neste mesmo aparelho |
| Centralizar | O app confirmou o comando |
| Lentes, suavização, correção e posição pelo PC, com o VR aberto | Aceitas; valor fora da faixa ignorado |
| Imagem de espera | Dois olhos, texto em português |
| Iniciar VR pela janela, primeira conexão | Vídeo do SteamVR no celular 19,6 s depois do clique, com o reinício único |
| Iniciar VR de novo | Cerca de 4 s |
| Centralizar pelo botão, com vídeo | Confirmado em 127 e 134 ms |
| Mudar a posição para Em pé e voltar, pela janela | Mudou no celular |

Três minutos seguidos de vídeo pelo cabo, com o celular parado, 1184 x 1056 por olho, 60 Hz, H.264, 30 Mbit/s:

| Medida | Mediana | 95 % | 99 % |
|---|---|---|---|
| Atraso calculado pelo servidor | 95 ms | 106 ms | 466 ms |
| Rede (cabo) | 13 ms | 20 ms | 227 ms |
| Decodificação e fila | 32 ms | 44 ms | 52 ms |

Foram 59 quadros por segundo e nenhum pacote perdido. O valor de 99 % vem de um único engasgo de 1,2 s, em que o cabo
parou de entregar dados. Antes dessa medição a ligação USB caiu duas vezes e voltou sozinha; a causa não foi isolada
(cabo, hub ou celular).

**LG K22 (LM-K200), Android 10:** não é compatível. Só roda programas de 32 bits e não tem giroscópio. O programa
recusa a instalação e explica o motivo.

## Interface

- As telas do Windows em `docs/images` são capturas da janela, com a transmissão acima em andamento.
- `android-inicio.png` e `android-vr.png` são capturas do POCO, com o endereço do celular coberto.
- `android-ajustes.png` é o código real do app desenhado no computador pelo Robolectric, com dados de exemplo. As telas
  Ajustes e Diagnóstico ainda não foram abertas em um aparelho.
- Conferido nos dois temas e idiomas; no Windows até 780 x 620, no app em 360 dp, 393 dp e deitado.

## O que não foi testado

| Item | Motivo |
|---|---|
| Sessão longa, com temperatura e bateria | A maior medição teve 3 minutos |
| Vídeo a 90 e 120 Hz no celular | Conectou a 120 Hz, mas não foi medido |
| Lentes no visor, sentido do giro e deriva | Precisa de alguém usando o visor |
| Calibração e toques na tela do app | Precisa de alguém com o celular na mão |
| Encontrar o PC pelo Wi-Fi no app | Precisa de um celular na rede |
| Botão de volante e atalho dentro de um jogo em tela cheia | Só a lógica e a área de trabalho |
| Regra de firewall | Pede administrador; nunca foi executada |
| Abrir o SteamVR pela Steam com o celular já esperando | O teste não foi concluído. Abra pelo OrbitBox VR |
| AMD e Intel | Só havia NVIDIA |
| Atualização a partir de um lançamento real do GitHub | Ainda não há lançamento. O caminho inteiro passou com um servidor local no lugar do GitHub |

## Problemas encontrados e corrigidos

- O app fechava ao entrar em VR em um POCO X5 Pro 5G com Android 14, sem QR de visor lido. Corrigido antes desta
  versão, coberto por teste nativo e confirmado no mesmo aparelho.
- Com a tela inicial do app aberta, o comando do PC para entrar em VR era descartado pelo Android. Corrigido e
  confirmado no aparelho.
- **A Steam caía depois de fechar o SteamVR.** Cerca de 4 s depois de o SteamVR fechar, a Steam carrega os drivers
  registrados, e o driver de vídeo a derruba. O driver não foi alterado: o programa o tira da lista assim que o SteamVR fecha.
- O servidor de vídeo caía quando o celular conectava antes de o visor estar pronto. O programa agora espera.
- A linha de estado continuava em "vai reiniciar" depois de conectar.

Durante o desenvolvimento, um teste abriu o endereço do SteamVR na Steam sem ele estar instalado, e a Steam começou a
instalá-lo sem autorização. O programa agora só abre o SteamVR quando ele está instalado por completo.

## Assinatura

O APK usa a chave **pública** de desenvolvimento (`android/app/orbitbox-dev.keystore`), que qualquer pessoa pode usar.
O instalador não tem assinatura digital e o SmartScreen pode avisar. Confira os arquivos pelo `SHA256SUMS.txt`.

Para repetir, veja [BUILD.md](BUILD.md).

# Plano de teste no PC e no POCO X5 Pro

**Validação em hardware pendente.** O vídeo já chegou ao POCO pelo cabo, mas nenhum roteiro abaixo foi
concluído com esta versão, e falta alguém com o visor. Anote o resultado em
[TEST-RESULTS.md](TEST-RESULTS.md) e anexe os registros do PC e o diagnóstico do celular.

Preparação: SteamVR instalado, POCO com depuração USB e "Instalar via USB" ligados, app em "Sem restrições" de
bateria, celular carregado e fora da capa.

## 1. Primeiro teste: 10 minutos, decide se o resto vale a pena

| Passo | Passa se |
|---|---|
| Instalar, conectar o cabo, clicar em Iniciar VR | SteamVR abre, reinicia no máximo uma vez e o celular mostra a sala |
| Girar a cabeça para os lados, cima e baixo | A imagem acompanha no sentido certo, sem inverter |
| Ctrl+Alt+F10 olhando para o lado | A frente muda para onde você olha; o horizonte continua reto |
| Observar 1 minuto parado | Sem tremor, sem alternar quadro antigo |

Se falhar, pare e exporte o relatório.

## 2. Centralizar

| Caso | Passa se |
|---|---|
| 0°, +90°, −90°, 180° | Sempre volta para a frente; repetir 5 vezes em cada |
| Olhando 30° para baixo, modo só direção | O horizonte não inclina |
| Reclinado, Centralizar tudo | A pose atual vira "reto" |
| 10 vezes seguidas, dentro do ETS2 | Cada uma responde; nenhum salto extra |
| Centralizar, tirar o cabo, reconectar | Não centraliza sozinho com comando velho |
| Botão do volante | Um aperto, uma centralização |
| Atalho já usado por outro programa | O programa avisa em Rastreamento |

## 3. Deriva

Celular imóvel na mesa, diagnóstico ligado. Anote o desvio da direção em 5, 15, 30 e 60 minutos. Repita com o
filtro Cardboard (Ajustes, Filtro de movimento) e com a Correção de desvio em Forte.

| Minutos | OrbitBox, Normal | OrbitBox, Forte | Cardboard |
|---|---|---|---|
| 5 | | | |
| 15 | | | |
| 30 | | | |
| 60 | | | |

## 4. Imagem e atraso

Mesmo trecho do ETS2, 5 minutos por linha. Copie da página Desempenho: fps no celular, fps no PC, atraso p50/p95/p99,
pacotes perdidos. Esse atraso é o que o servidor calcula. Para o valor real do movimento à tela, filme o celular e um
objeto girando juntos a 240 fps e conte os quadros.

| Perfil | Cabo | Wi-Fi 5 GHz |
|---|---|---|
| 60 fps, 30 Mbit/s, H.264 | | |
| 72 fps | | |
| 90 fps | | |
| 120 fps | | |
| 60 fps, HEVC | | |

## 5. Conexão

| Caso | Passa se |
|---|---|
| Cabo: "Dados recebidos pelo celular" em Desempenho | O número do cabo acompanha a taxa; o do Wi-Fi fica perto de zero |
| Cabo com o Wi-Fi do celular desligado | Funciona igual |
| Tirar o cabo 10 s e pôr de volta | Volta sozinho, sem reiniciar nada |
| Fechar o app no celular | O programa reabre |
| Cabo só de carga | O programa diz que não há celular no cabo |
| Depuração não autorizada | O programa pede para aceitar no celular |
| Trocar cabo por Wi-Fi com o jogo aberto | Troca sem reiniciar o SteamVR |
| Tela apagada, ligação recebida, botão início | Volta sem travar |

## 6. Uma hora de ETS2

Anote temperatura, bateria no começo e no fim, quedas e quantas vezes centralizou. Passa se não travar e o atraso
p95 do fim ficar perto do p95 do começo.

## 7. Interface nova

| Caso | Passa se |
|---|---|
| App em português e inglês, claro e escuro, em pé e deitado | Nada cortado |
| Mudar lentes, suavização e posição pelo PC durante o VR | Muda na hora no celular |
| Calibrar pelo PC com o celular na mesa | O PC diz "Calibrado" |
| Wi-Fi: abrir o app com o programa aberto | O app mostra o nome do computador |
| Dentro do VR, tocar na tela | Os controles aparecem e somem em 3 segundos |
| Sair do VR depois de 1 minuto | O Início mostra o computador e a última sessão |

## 8. Instalação

Instalar por cima, voltar à versão anterior, desinstalar. Depois confira que a Steam, o SteamVR e outros programas
de VR continuam funcionando.

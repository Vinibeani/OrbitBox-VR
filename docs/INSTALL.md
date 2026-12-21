# Instalação

## O que você precisa

- Windows 10 ou 11 de 64 bits, Steam e **SteamVR** (grátis na Steam, cerca de 5,5 GB).
- Celular com Android 8 ou mais novo, de 64 bits, e um visor tipo VR Box.
- Cabo USB **de dados**. Cabos só de carga não funcionam.

## Primeira vez, pelo cabo

1. Rode o `OrbitBoxVR-Setup.exe`. Ele instala só para o seu usuário e não pede administrador. O Windows pode mostrar
   "editor desconhecido", porque o programa não tem assinatura paga; confira o arquivo com o `SHA256SUMS.txt`.
2. No celular, ligue a depuração USB: Configurações, Sobre o telefone, toque 7 vezes em "Versão do sistema". Depois,
   em Opções do desenvolvedor, ligue **Depuração USB**. Em Xiaomi e POCO ligue também **Instalar via USB**.
3. Conecte o cabo e aceite "Permitir depuração USB" no celular.
4. No OrbitBox VR, clique em **Iniciar VR**. Ele pergunta antes de baixar o ADB do Google e antes de instalar o app.
5. Na primeira conexão o SteamVR reinicia uma vez, sozinho.
6. Ponha o celular no visor, olhe para a frente e use **Centralizar visão**.

Nas próximas vezes: cabo e **Iniciar VR**.

Abra sempre pelo OrbitBox VR. Aberto pela Steam, o SteamVR não acha o celular: o driver só fica registrado enquanto o
SteamVR aberto pelo programa está em uso, porque fora disso ele derruba a Steam.

## Sem cabo

1. Deixe celular e PC na mesma rede de 5 GHz, com o PC de preferência ligado ao roteador por cabo. Use só uma rede
   em que você confia: o tráfego não é cifrado.
2. Em Início, escolha **Wi-Fi**. Em Configurações, clique em **Liberar na rede local**.
3. Abra o app no celular. Ele mostra o nome do PC quando o encontra. Toque em **Entrar em VR**.
4. Clique em **Iniciar VR** no PC e confirme que o celular é o seu.
5. Se o Windows perguntar sobre o `vrserver.exe`, permita só em redes **privadas**. Recusar cria um bloqueio.
6. Se o celular não aparecer, escreva em Configurações, **Endereço do celular**, o número mostrado no app.

O app precisa estar instalado antes: use o cabo uma vez ou copie o `OrbitBoxVR-<versão>.apk` para o celular.

## Atualizar, voltar e remover

- **Atualizar:** o programa procura a versão nova no GitHub ao abrir e a cada 6 horas. Quando ela existe, aparece uma
  barra com o botão **Atualizar**: ele baixa, confere, instala e reabre o programa. Os ajustes ficam. O SteamVR precisa
  estar fechado. Depois, ligue o celular pelo cabo: o programa oferece a versão nova do app.
- **Atualizar sem internet:** rode o instalador novo com o SteamVR fechado.
- **Voltar:** Configurações, **Versão anterior**, com o SteamVR fechado.
- **Remover:** Configurações do Windows, Aplicativos, OrbitBox VR. Steam e SteamVR não são alterados. O app do
  celular é removido no celular.

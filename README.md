# OrbitBox VR

<img src="docs/images/logo.png" width="96" alt="">

Use seu celular como visor do SteamVR. O computador desenha o jogo, o celular mostra a imagem no visor tipo
Cardboard e devolve o movimento da cabeça. Funciona pelo cabo USB ou pelo Wi-Fi, sem conta, sem assinatura e sem
enviar dados a ninguém.

![Tela inicial do OrbitBox VR no Windows](docs/images/windows-inicio.png)

## O que precisa

- Windows 10 ou 11 de 64 bits, Steam e SteamVR (grátis).
- Celular com Android 8 ou mais novo, de 64 bits e com giroscópio, e um visor tipo Cardboard ou VR Box.
- Cabo USB de dados (recomendado) ou Wi-Fi de 5 GHz.

## Começar

1. Rode o `OrbitBoxVR-Setup.exe`. Ele já traz tudo, inclusive o app do celular.
2. Ligue a depuração USB no celular e conecte o cabo.
3. Abra o OrbitBox VR e clique em **Iniciar VR**.

Dentro do jogo, **Ctrl + Alt + F10** centraliza a visão. O passo a passo está em
[docs/INSTALL.md](docs/INSTALL.md).

## Situação desta versão

A 1.0.0 transmite o SteamVR pelo cabo para um POCO X5 Pro 5G, a 59 quadros por segundo e com atraso típico de 95 ms.
O conforto no visor, a deriva em uma sessão longa, o Wi-Fi com celular real e o botão de volante ainda precisam de
testes. Veja o que passou e o que falta em [docs/TEST-RESULTS.md](docs/TEST-RESULTS.md).

O celular mede para onde você olha (3DoF). Ele não segue a posição do corpo (6DoF).

## Telas

| Windows | Celular |
|---|---|
| ![Desempenho](docs/images/windows-desempenho.png) | ![App do celular](docs/images/android-inicio.png) |

![Tela de espera dentro do VR](docs/images/android-vr.png)

As telas do Windows mostram um celular simulado no mesmo computador; o atraso delas não é o de um celular real.

## Documentação

| | |
|---|---|
| [Instalação](docs/INSTALL.md) | Primeira vez, Wi-Fi, atualizar e remover |
| [Uso](docs/MANUAL.md) | Centralizar, lentes, qualidade e problemas comuns |
| [Compilação](docs/BUILD.md) | App, instalador, testes e lançamento |
| [Arquitetura](docs/ARCHITECTURE.md) | Partes, protocolos, portas e segurança |
| [Resultados dos testes](docs/TEST-RESULTS.md) e [roteiro físico](docs/PHYSICAL-TESTS.md) | O que foi medido e o que falta |
| [Histórico](CHANGELOG.md) | Novidades de cada versão |

Para ajudar, veja [CONTRIBUTING.md](CONTRIBUTING.md). Para avisar sobre uma falha de segurança, [SECURITY.md](SECURITY.md).

## In English

OrbitBox VR turns an Android phone in a Cardboard-style viewer into a SteamVR headset, over USB or Wi-Fi. The program
and the app are available in English; they follow the system's language. Run `OrbitBoxVR-Setup.exe`, turn on USB
debugging, plug in the phone and press **Start VR**. Tracking is 3DoF. The documentation is in Portuguese for now.

## Autor

**Marcos Vinicius Beani de Oliveira**, [github.com/Vinibeani](https://github.com/Vinibeani)

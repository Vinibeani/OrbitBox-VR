# Segurança

## Avisar sobre uma falha

Use **Security, Report a vulnerability** neste repositório, que abre uma conversa privada. Não abra uma issue pública.
Diga a versão, como repetir e o que alguém conseguiria fazer. Só a versão mais recente recebe correções.

## Limites conhecidos

- **Use só em redes em que você confia.** Pelo Wi-Fi, a imagem, o som e os movimentos passam sem cifra.
- O servidor de vídeo escuta na porta 8082 em todas as interfaces e não tem senha. A regra criada em Configurações
  bloqueia essa porta na rede. Pelo cabo, o vídeo fica só em `127.0.0.1`.
- Com o Wi-Fi escolhido, o programa anuncia o nome do computador na rede local para o celular encontrá-lo.
- A depuração USB dá controle amplo do celular ao PC autorizado. Desligue-a quando não usar.
- O instalador não tem assinatura digital, e o APK de desenvolvimento usa uma chave pública. Confira o
  `SHA256SUMS.txt` do lançamento.

Detalhes em [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).

# Contribuir

Obrigado por ajudar. Testes em aparelhos diferentes são o que mais falta: siga
[docs/PHYSICAL-TESTS.md](docs/PHYSICAL-TESTS.md) e abra uma issue com o resultado.

## Relatar um problema

Use o modelo de issue. Anexe os registros do PC (Configurações, Exportar) e do celular (Diagnóstico, Exportar
diagnóstico). Leia os arquivos antes de enviar.

## Mudar o código

1. Veja como compilar em [docs/BUILD.md](docs/BUILD.md) e como as partes se ligam em
   [docs/ARCHITECTURE.md](docs/ARCHITECTURE.md).
2. Faça mudanças pequenas, uma ideia por pull request, com um teste para cada lógica nova.
3. Antes de enviar, rode os testes e `./gradlew spotlessApply`. Para C++, `make format` (clang-format 16).
4. Diga o que você testou em aparelho e o que não testou.

## O que não pode mudar

- O driver de vídeo é distribuído sem alteração, e o `ALVR Dashboard.exe` mantém esse nome.
- Nada é enviado a terceiros e nada exige conta.
- O programa não liga a depuração USB nem desliga proteções do Windows.

# Compilação

## Aplicativo Android

Precisa de Java 17, Android SDK 34, NDK 26.1.10909125, Rust com o alvo `aarch64-linux-android`, `cargo-ndk` e
`cbindgen`. No Windows, rode os scripts no Git Bash.

```
git submodule update --init
cd android
bash prepare-alvr-deps.sh     # uma vez: dependências nativas
./gradlew spotlessCheck :app:testReleaseUnitTest :app:lintRelease :app:assembleRelease
```

O APK sai em `app/build/outputs/apk/release/`.

## Instalador do Windows

Usa o compilador C# que vem com o Windows; não precisa do Visual Studio. O pacote do driver é conferido pelo
SHA-256.

```
windows\build.ps1 -Streamer <alvr_streamer_windows.zip v20.14.1> -Apk <apk> [-Repository dono/OrbitBox-VR]
windows\test-installer.ps1
```

O resultado fica em `dist\`: `OrbitBoxVR-Setup.exe`, o APK e o `SHA256SUMS.txt`. `-Repository` liga os links do GitHub
e a busca por atualizações e já vem com este repositório; vazio, desliga os dois.

## Testes

```
g++ -std=c++17 -O2 -I android/app/src/main/cpp tests/native/tracking_test.cpp -o tracking_test && ./tracking_test
node tests/native/run-wasm.mjs                     # o mesmo, sem compilador C++ além do NDK
bash tests/integration/build.sh                    # servidor e cliente reais presos a 127.0.0.1
windows\.work\OrbitBox.Tests.exe <server.exe> <client.exe>
```

## Assinatura

Sem mais nada, o APK é assinado com `android/app/orbitbox-dev.keystore`. Essa chave e a senha são públicas, para que
qualquer compilação atualize a anterior. Ela **não** prova quem fez o APK.

Para lançar, crie a chave `orbitbox-release.keystore` (alias `orbitbox`), guarde-a fora do repositório e informe:

| Local | Segredo no GitHub | Conteúdo |
|---|---|---|
| `android/app/orbitbox-release.keystore` | `KEYSTORE` | O arquivo em base64 |
| variável `Store` | `STORE` | Senha do arquivo |
| variável `Key` | `KEY` | Senha da chave |

Trocar de chave obriga quem já usa o app a desinstalar antes de atualizar.

## Lançar

1. Aumente `VERSION` e `VERSION_NAME` em `android/version.properties`. O Windows usa os mesmos valores. `VERSION`
   precisa crescer também entre betas, porque o programa compara esse número com o do app instalado.
2. Escreva a primeira seção do `CHANGELOG.md`. Ela aparece em Sobre e vira o texto do lançamento.
3. Rode a ação **Prepare release**. Ela compila, testa e deixa um rascunho com os três arquivos.
4. Confira o rascunho e publique à mão. Quem já tem o programa recebe a oferta de atualizar.

O programa só enxerga os lançamentos com o repositório **público**.

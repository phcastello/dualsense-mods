# Publicação

O código está em https://github.com/phcastello/dualsense-mods, sob a GPL-3.0, e os pacotes ficam em
[Releases](https://github.com/phcastello/dualsense-mods/releases). **Ainda não há pacote no Thunderstore.**
Este documento é o roteiro para publicar versões.

## Antes de publicar um pacote

1. **Licença.** GPL-3.0, somente a versão 3. O `LICENSE` da raiz vai dentro do ZIP e o guia do pacote
   aponta para o código-fonte. O código da versão publicada precisa estar no repositório.
2. **Regras das lojas.** Leia-as antes de enviar: no Thunderstore, as
   [regras gerais](https://wiki.thunderstore.io/moderation/global-rules) e a
   [página sobre IA](https://wiki.thunderstore.io/llms-and-ai-generated-files); o Nexus Mods pede em todo
   envio uma declaração sobre uso de IA.
3. **Identificador de autor.** O pacote usa `phcastello`. No Thunderstore esse nome é o da
   *equipe* (team) que envia o pacote e precisa ser exatamente igual, com as mesmas maiúsculas.
   O nome da equipe não pode ser mudado depois. Se não estiver disponível lá, gere o pacote com outro: `./build/build.ps1 -Game NineSols -Author OutroNome`.
4. **Validação.** Confira [validacao-nine-sols.md](validacao-nine-sols.md): a versão a publicar
   deve ser a que está registrada ali, com o mesmo SHA-256.
5. **Conteúdo.** O pacote sai de `./build/build.ps1 -Game NineSols`, que recusa qualquer arquivo fora da
   lista e qualquer dado da máquina. Rode-o **antes** da validação: um ZIP validado não é gerado de novo,
   porque o commit fica gravado nas DLLs e o SHA-256 muda.

## O que é cada arquivo de download

| Arquivo | O que é | Para quem |
|---|---|---|
| `NineSolsDualSense-X.Y.Z-Setup.cmd` | Instalador de dois cliques: baixa o carregador e o ZIP, confere e instala | Quem vai jogar |
| `phcastello-NineSolsDualSense-X.Y.Z.zip` | O mod pronto, no formato do Thunderstore/r2modman | Quem usa r2modman ou instala à mão |
| `SHA256SUMS.txt` | Somas do ZIP e do instalador | Quem quiser conferir |
| `NineSolsDualSense-X.Y.Z-notas.md` | Notas curtas da versão | Texto da release |
| **Source code (zip / tar.gz)** | Cópia do código-fonte que o GitHub gera sozinho em toda release | Quem vai programar. **Não é instalável.** |

Deixe essa diferença escrita no texto da release (as notas geradas já trazem a frase).

## Texto pronto para a página

**Título:** Nine Sols DualSense

**Descrição curta (até 250 caracteres, já no `manifest.json`):**
DualSense haptics for Nine Sols: distinct feedback for perfect, imprecise and late parries,
damage impact, low-health lightbar, talisman, charged attack. Bluetooth, keeps Steam Input.

**Descrição longa:** use o `README.md` do pacote (`games/nine-sols/package/README.md`), que já
está em inglês e português.

**Compatibilidade**

- Nine Sols, versão da Steam, build 21343987 (`202512301623.bbde385f.0`), Windows.
- BepInExPack 5.4.2305 (dependência declarada).
- DualSense por Bluetooth (cabo não testado), com Steam Input ativado para o jogo. Barra de luz e
  gatilhos dependem do Steam Input; a vibração funciona com qualquer controle que o jogo reconheça.
- Não depende de outros mods. Não foi testado junto com outros mods que alterem a vibração.

**Limitações** (resumo; a lista completa está em [nine-sols-saida.md](nine-sols-saida.md))

- "Tentativa atrasada" é uma inferência cautelosa e fica em silêncio nos casos ambíguos.
- A resistência no gatilho só existe se o ataque estiver em L2 ou R2; o mod não remapeia nada.
- Uma atualização do jogo pode desativar um efeito até o mod ser atualizado; o registro avisa qual.

**Categoria no Thunderstore:** Mods.

## Instalador de dois cliques

O instalador traz gravados a versão, o endereço e o SHA-256 do ZIP, e só aceita exatamente aquele arquivo.
Gere-o do ZIP que vai para a release, depois de ele estar definitivo:

```powershell
./build/make-installer.ps1 -Zip dist/phcastello-NineSolsDualSense-0.1.0.zip
```

- Se o ZIP for trocado na release, o instalador precisa ser gerado e enviado de novo.
- O BepInExPack também tem versão e SHA-256 fixos, no modelo `games/nine-sols/install/setup.template.cmd`.
- Ele baixa o ZIP da release **publicada**: durante o rascunho o endereço ainda não existe. Para testar
  antes, deixe os dois ZIPs na mesma pasta do instalador e ele os usa, se o SHA-256 conferir.
- O arquivo não é assinado, e o navegador ou o Windows podem avisar. Não peça a ninguém para desligar
  proteção nenhuma.

## Release no GitHub

Os commits usam o nome `phcastello` e um e-mail fictício (`phcastello@example.invalid`), de
propósito: o e-mail de um commit fica público para sempre.

1. Confira que o código da versão já foi enviado (`git status` limpo e `git push` feito).
2. Com o ZIP validado em `dist/`, rode `./build/make-installer.ps1 -Zip dist/phcastello-NineSolsDualSense-0.1.0.zip`.
   Ele gera o instalador e o `SHA256SUMS.txt`.
3. Crie o rascunho com os três arquivos e o texto de `docs/releases/`, apontando para o commit do pacote:
   ```powershell
   gh release create nine-sols-v0.1.0 --draft --target COMMIT_DO_PACOTE --title "Nine Sols DualSense 0.1.0" --notes-file docs/releases/nine-sols-0.1.0.md dist/NineSolsDualSense-0.1.0-Setup.cmd dist/phcastello-NineSolsDualSense-0.1.0.zip dist/SHA256SUMS.txt
   ```
   Para trocar ou acrescentar arquivos depois:
   ```powershell
   gh release upload nine-sols-v0.1.0 dist/NineSolsDualSense-0.1.0-Setup.cmd dist/SHA256SUMS.txt --clobber
   ```
4. Abra o rascunho no site, revise o texto e os anexos e só então clique em **Publish release**.
   Um rascunho só é visível para quem pode editar o repositório.

### Sobre o workflow

O rascunho criado pelo CI serve só para conferência: ele compila contra referências públicas de uma versão
**anterior** do jogo, então o ZIP tem outro SHA-256, e ele não inclui o instalador. Antes de publicar, troque os
anexos pelos três arquivos locais.

`.github/workflows/build.yml` só roda por disparo manual. A permissão padrão é somente
leitura; o único job com escrita é o que cria o **rascunho** de release, e ele só existe
quando `draft_release` é marcado. O workflow não envia arquivo de jogo a lugar nenhum: para
compilar o adaptador ele baixa, só na máquina do CI, o repositório público
`nine-sols-modding/libs-stripped` (assinaturas sem corpo de método) em um commit fixo. Esse
repositório é de terceiros, não tem arquivo de licença e está em uma versão do jogo de
janeiro de 2025; se preferir não depender dele, use sempre `target = core` e publique o ZIP local.

## Primeira publicação no Thunderstore

1. Entre em thunderstore.io com GitHub, Discord ou Overwolf e, em *Teams*, crie uma equipe com o
   nome exato do autor do pacote (`phcastello`).
2. Na comunidade **Nine Sols**, use **Upload**, escolha a equipe, a comunidade e as categorias
   e envie o ZIP **intacto** de `dist/`.
3. O site valida o pacote na hora (manifesto, ícone 256x256, README sem BOM). O mesmo conjunto
   de regras já é conferido pelo `build.ps1`.
4. Depois de publicado, o r2modman passa a instalar o mod pela aba **Online**, puxando o
   BepInExPack sozinho; o *Import local mod* deixa de ser necessário.

Uma versão publicada no Thunderstore não pode ser substituída nem apagada pelo autor (dá para marcá-la
como obsoleta e corrigir o README e o CHANGELOG pela página). Para corrigir o mod, aumente o número
da versão no `.csproj`, crie `docs/releases/nine-sols-X.Y.Z.md`, atualize o `CHANGELOG.md` do
pacote e gere de novo.

## Próximas versões

1. Altere `<Version>` em `games/nine-sols/src/NineSolsDualSense/NineSolsDualSense.csproj`.
2. Acrescente a entrada em `games/nine-sols/package/CHANGELOG.md` e crie as notas em `docs/releases/`.
3. Faça o commit, rode `./build/build.ps1 -Game NineSols`, repita a validação com esse ZIP e registre em
   `validacao-nine-sols.md`.
4. Publique como acima. As preferências de quem já usa (`BepInEx/config/phcastello.NineSolsDualSense.cfg`)
   são preservadas na atualização.

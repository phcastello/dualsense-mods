# Publicação

Nada foi publicado até aqui: não existe repositório remoto, nenhum push foi feito e nenhum
pacote foi enviado ao Thunderstore. Este documento é o roteiro para quando você decidir publicar.

## Antes de qualquer publicação

1. **Licença.** Preencha a decisão em [LICENCA-PENDENTE.md](../LICENCA-PENDENTE.md) e adicione
   o arquivo `LICENSE`. Sem isso, não publique.
2. **Identificador de autor.** O pacote usa `phcastello`. No Thunderstore esse nome é o da
   *equipe* (team) que envia o pacote e precisa ser exatamente igual, com as mesmas maiúsculas.
   Se o nome não estiver disponível lá, gere o pacote com outro: `./build/build.ps1 -Game NineSols -Author OutroNome`.
3. **Validação.** Confira [validacao-nine-sols.md](validacao-nine-sols.md): a versão a publicar
   deve ser a que está registrada ali, com o mesmo SHA-256.
4. **Conteúdo.** Rode `./build/build.ps1 -Game NineSols`. O script recusa qualquer arquivo
   fora da lista e qualquer dado da máquina dentro do pacote.

## O que é cada arquivo de download

| Arquivo | O que é | Para quem |
|---|---|---|
| `phcastello-NineSolsDualSense-X.Y.Z.zip` | O mod pronto, no formato do Thunderstore/r2modman | Quem vai jogar |
| `SHA256SUMS.txt` | Somas para conferir que o ZIP não foi alterado | Quem quiser conferir |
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
- DualSense por Bluetooth ou cabo, com Steam Input ativado para o jogo. Barra de luz e
  gatilhos dependem do Steam Input; a vibração funciona com qualquer controle que o jogo reconheça.
- Não depende de outros mods. Não foi testado junto com outros mods que alterem a vibração.

**Limitações** (resumo; a lista completa está em [nine-sols-saida.md](nine-sols-saida.md))

- "Tentativa atrasada" é uma inferência cautelosa e fica em silêncio nos casos ambíguos.
- A resistência no gatilho só existe se o ataque estiver em L2 ou R2; o mod não remapeia nada.
- Uma atualização do jogo pode desativar um efeito até o mod ser atualizado; o registro avisa qual.

**Categorias sugeridas no Thunderstore:** Mods (e "Client-side", se existir na comunidade).

## Primeira publicação no GitHub

O repositório local já está pronto (um commit por etapa, ramo `main`, sem remoto). Os commits
usam o nome `phcastello` e um e-mail fictício (`phcastello@example.invalid`), de propósito: o
e-mail de um commit fica público para sempre. Se quiser que eles apareçam ligados à sua conta,
troque pelo endereço *noreply* que o GitHub mostra em *Settings → Emails* **antes** do primeiro push:

```powershell
git config user.email SEU-ENDERECO@users.noreply.github.com
```
```powershell
git rebase --root --exec "git commit --amend --no-edit --reset-author"
```

Isso reescreve os commits; o identificador anotado em `validacao-nine-sols.md` passa a ser outro.

Passos, todos seus:

1. Crie um repositório **vazio** no GitHub (sem README nem licença gerados lá).
2. Na pasta do projeto:
   ```powershell
   git remote add origin https://github.com/SEU-USUARIO/dualsense-mods.git
   ```
   ```powershell
   git push -u origin main
   ```
3. Confira no site que não subiu nada de `dist/`, nenhuma DLL e nenhum `local.props`
   (o `.gitignore` já barra esses casos).
4. Release, de uma das duas formas:
   - **Pela sua máquina (recomendado):** é o ZIP validado no jogo.
     ```powershell
     gh release create nine-sols-v0.1.0 --draft --title "Nine Sols DualSense 0.1.0" --notes-file dist/NineSolsDualSense-0.1.0-notas.md dist/phcastello-NineSolsDualSense-0.1.0.zip dist/SHA256SUMS.txt
     ```
   - **Pelo CI:** em *Actions → build → Run workflow*, escolha `target = nine-sols` e marque
     `draft_release`. O CI compila contra referências públicas de uma versão **anterior** do
     jogo (as DLLs do jogo não estão nem podem estar no repositório), então o ZIP dele tem
     SHA-256 diferente do seu. Use-o para conferência ou troque o anexo pelo ZIP local antes
     de publicar:
     ```powershell
     gh release upload nine-sols-v0.1.0 dist/phcastello-NineSolsDualSense-0.1.0.zip dist/SHA256SUMS.txt --clobber
     ```
5. Abra o rascunho no site, revise o texto e os anexos e só então clique em **Publish release**.
   Um rascunho só é visível para quem pode editar o repositório.

### Sobre o workflow

`.github/workflows/build.yml` só roda por disparo manual. A permissão padrão é somente
leitura; o único job com escrita é o que cria o **rascunho** de release, e ele só existe
quando `draft_release` é marcado. O workflow não envia arquivo de jogo a lugar nenhum: para
compilar o adaptador ele baixa, só na máquina do CI, o repositório público
`nine-sols-modding/libs-stripped` (assinaturas sem corpo de método) em um commit fixo. Esse
repositório é de terceiros, não tem arquivo de licença e está em uma versão do jogo de
janeiro de 2025; se preferir não depender dele, use sempre `target = core` e publique o ZIP local.

## Primeira publicação no Thunderstore

1. Entre em thunderstore.io e crie uma equipe com o nome exato do autor do pacote (`phcastello`).
2. Na comunidade **Nine Sols**, use **Upload**, escolha a equipe, a comunidade e as categorias
   e envie o ZIP **intacto** de `dist/`.
3. O site valida o pacote na hora (manifesto, ícone 256x256, README sem BOM). O mesmo conjunto
   de regras já é conferido pelo `build.ps1`.
4. Depois de publicado, o r2modman passa a instalar o mod pela aba **Online**, puxando o
   BepInExPack sozinho; o *Import local mod* deixa de ser necessário.

Uma versão publicada no Thunderstore não pode ser substituída: para corrigir, aumente o número
da versão no `.csproj`, crie `docs/releases/nine-sols-X.Y.Z.md`, atualize o `CHANGELOG.md` do
pacote e gere de novo.

## Próximas versões

1. Altere `<Version>` em `games/nine-sols/src/NineSolsDualSense/NineSolsDualSense.csproj`.
2. Acrescente a entrada em `games/nine-sols/package/CHANGELOG.md` e crie as notas em `docs/releases/`.
3. `./build/build.ps1 -Game NineSols`, repita a validação e registre em `validacao-nine-sols.md`.
4. Publique como acima. As preferências de quem já usa (`BepInEx/config/phcastello.NineSolsDualSense.cfg`)
   são preservadas na atualização.

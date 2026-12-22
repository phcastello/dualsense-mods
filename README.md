# dualsense-mods

Mods de retorno tátil para o DualSense em jogos de PC, guiados por eventos reais do jogo.
Um núcleo pequeno e independente de jogo decide **o que** o controle faz; cada jogo tem um
adaptador próprio que só **observa** o jogo e entrega a saída ao controle.

*English: DualSense haptics mods for PC games. A small game-agnostic core turns game events
into controller output; each game has its own thin adapter. To play, see
[Download and install](#download-and-install-english).*

| Jogo | Pacote | Estado |
|---|---|---|
| Nine Sols (Steam) | [`games/nine-sols`](games/nine-sols/package/README.md) | 0.1.0, veja [validação](docs/validacao-nine-sols.md) |

## Baixar e instalar

**Automático (recomendado)**

1. Feche o jogo. Na página **[Releases](https://github.com/phcastello/dualsense-mods/releases/latest)**, em **Assets**, baixe **`NineSolsDualSense-X.Y.Z-Setup.cmd`**.
2. Abra o arquivo com dois cliques. Ele acha o jogo na Steam, baixa o que falta, confere e instala. Não precisa baixar mais nada.
3. Quando aparecer **Pronto!**, abra o Nine Sols pela Steam, como sempre. No jogo, **F7** abre os ajustes e os testes.

O navegador ou o Windows podem avisar que o arquivo é desconhecido, porque ele não tem assinatura digital. Se você o baixou desta página e aparecer *O Windows protegeu o computador*, clique em **Mais informações → Executar assim mesmo**. Se o Controle Inteligente de Aplicativos do Windows 11 estiver ativado, ele pode bloquear este tipo de arquivo; nesse caso, use uma das outras formas abaixo. O arquivo é um texto: dá para abrir no Bloco de Notas e ler tudo o que ele faz. Ele não pede administrador e não mexe nos saves, na Steam nem nos arquivos originais do jogo.

A barra de luz e os gatilhos precisam da **Entrada Steam** (Steam Input). Confira na Steam: botão direito no jogo → **Propriedades → Controle → Ativar a Entrada Steam**. Sem ela, só a vibração funciona.

<details><summary>Outras formas: r2modman ou manual</summary>

Nas duas, baixe **`phcastello-NineSolsDualSense-X.Y.Z.zip`**. *Source code* é o código-fonte e não é instalável.

**r2modman**

1. Instale o [r2modman](https://thunderstore.io/package/ebkr/r2modman/), escolha **Nine Sols** e um perfil.
2. Na aba **Online**, instale o **BepInExPack** (de BepInEx).
3. Em **Settings → Profile → Import local mod**, selecione o ZIP, sem descompactar nem renomear.
4. Abra o jogo por **Start modded**.

**Manual**

1. Baixe o [BepInExPack](https://thunderstore.io/c/nine-sols/p/BepInEx/BepInExPack/) (*Manual Download*) e copie o **conteúdo** da pasta `BepInExPack` para junto do `NineSols.exe`.
2. Descompacte o ZIP em `BepInEx/plugins/NineSolsDualSense/`.
3. Abra o jogo pela Steam.

</details>

## Jogar sem os mods

Nada é apagado, e vale para todos os mods do jogo. Feche o jogo antes.

- **Pelo instalador:** abra o mesmo arquivo `Setup.cmd` de novo, digite **2** (*Desligar os mods*) e aperte Enter. Para voltar, abra de novo e digite **2** (*Ligar os mods de novo*).
- **À mão:** ao lado do `NineSols.exe`, abra o `doorstop_config.ini` no Bloco de Notas e troque `enabled = true` por `enabled = false`. Para voltar, desfaça a troca.
- **No r2modman:** use **Start vanilla**.

## Remover e deixar o jogo como era

- **Pelo instalador:** abra o mesmo arquivo `Setup.cmd` de novo, digite **3** (*Remover*) e diga se quer apagar também os seus ajustes. O carregador de mods só sai se foi este instalador que o pôs e se não houver outros mods.
- **No r2modman:** desinstale o mod no perfil. O jogo aberto pela Steam já não usa os mods do r2modman. Ele deixa `winhttp.dll`, `doorstop_config.ini` e `.doorstop_version` ao lado do `NineSols.exe`: sozinhos, não fazem nada, e você pode apagá-los se não tiver mods instalados direto na pasta do jogo.
- **À mão:** apague a pasta `BepInEx/plugins/NineSolsDualSense`. Se não usa outros mods, apague também, ao lado do `NineSols.exe`, a pasta `BepInEx` e os arquivos `winhttp.dll`, `doorstop_config.ini` e `.doorstop_version`. Se você usou o instalador, prefira a opção 3 dele, que também devolve o que havia antes. Se já apagou e sobrou um arquivo terminado em `.antes-do-mod`, tire esse final do nome.

Os saves e os arquivos originais do jogo nunca são alterados, então não há nada a restaurar neles.

O guia completo, com ajustes e limites, vem dentro do ZIP e está [aqui](games/nine-sols/package/README.md).

## Download and install (English)

**Automatic (recommended)**

1. Close the game. On the **[Releases](https://github.com/phcastello/dualsense-mods/releases/latest)** page, under **Assets**, download **`NineSolsDualSense-X.Y.Z-Setup.cmd`**.
2. Double-click it. It finds the game through Steam, downloads what is missing, verifies it and installs it. There is nothing else to download.
3. When it says **Done!**, start Nine Sols from Steam as usual. In game, **F7** opens the settings and tests.

Your browser or Windows may warn that the file is unknown, because it has no digital signature. If you got it from this page and see *Windows protected your PC*, click **More info → Run anyway**. If Smart App Control is on in Windows 11, it may block this type of file; in that case use one of the other ways below. The file is plain text: you can open it in Notepad and read everything it does. It does not ask for administrator rights and does not touch your saves, Steam or the original game files.

The lightbar and the triggers need **Steam Input**. Check it in Steam: right-click the game → **Properties → Controller → Enable Steam Input**. Without it, only vibration works.

<details><summary>Other ways: r2modman or by hand</summary>

For both, download **`phcastello-NineSolsDualSense-X.Y.Z.zip`**. *Source code* is the sources, not the installable mod.

**r2modman**

1. Install [r2modman](https://thunderstore.io/package/ebkr/r2modman/), choose **Nine Sols** and a profile.
2. In the **Online** tab, install **BepInExPack** (by BepInEx).
3. In **Settings → Profile → Import local mod**, pick the ZIP as it is: do not unzip or rename it.
4. Start the game with **Start modded**.

**By hand**

1. Download [BepInExPack](https://thunderstore.io/c/nine-sols/p/BepInEx/BepInExPack/) (*Manual Download*) and copy the **contents** of its `BepInExPack` folder next to `NineSols.exe`.
2. Unzip the ZIP into `BepInEx/plugins/NineSolsDualSense/`.
3. Start the game from Steam.

</details>

## Play without the mods

Nothing is deleted, and it applies to every mod of the game. Close the game first.

- **With the installer:** open the same `Setup.cmd` file again, type **2** (*Turn the mods off*) and press Enter. To go back, open it again and type **2** (*Turn the mods on again*).
- **By hand:** next to `NineSols.exe`, open `doorstop_config.ini` in Notepad and change `enabled = true` to `enabled = false`. To go back, undo the change.
- **In r2modman:** use **Start vanilla**.

## Remove it and leave the game as it was

- **With the installer:** open the same `Setup.cmd` file again, type **3** (*Remove*) and say whether to delete your settings too. The mod loader is only removed if this installer put it there and there are no other mods.
- **In r2modman:** uninstall the mod from the profile. The game started from Steam does not use r2modman's mods. It leaves `winhttp.dll`, `doorstop_config.ini` and `.doorstop_version` next to `NineSols.exe`: on their own they do nothing, and you can delete them if you have no mods installed directly in the game folder.
- **By hand:** delete the folder `BepInEx/plugins/NineSolsDualSense`. If you use no other mods, also delete, next to `NineSols.exe`, the `BepInEx` folder and the files `winhttp.dll`, `doorstop_config.ini` and `.doorstop_version`. If you used the installer, prefer its option 3, which also restores what was there before. If you already deleted things and a file ending in `.antes-do-mod` is left, remove that ending from its name.

Your saves and the original game files are never changed, so there is nothing to restore in them.

The full guide (settings, limits) is inside the ZIP and [here](games/nine-sols/package/README.md).

## Estrutura

```
src/core/DualSenseHaptics.Core/        núcleo: eventos -> padrões, prioridade, duração, cancelamento,
                                       alerta de vida, restauração. Não conhece jogo, Unity nem BepInEx.
src/core/DualSenseHaptics.Core.Tests/  testes com relógio e controle simulados
tools/HapticReplay/                    reexecuta em simulação um registro gravado pelo mod
games/<jogo>/src/                      adaptador do jogo (ganchos, saída, tela de ajustes)
games/<jogo>/package/                  o que vai no ZIP além das DLLs (manifesto, guia, ícone)
games/<jogo>/install/                  modelo do instalador de dois cliques
build/build.ps1                        um comando: testa, compila e empacota
build/make-installer.ps1               gera o instalador de um ZIP já pronto
docs/                                  arquitetura, validação, publicação, notas de versão
dist/                                  pacotes gerados (não versionado)
```

## Compilar

Requisito: SDK do .NET 10. O núcleo, os testes e a ferramenta de replay **não precisam de
nenhum arquivo de jogo**:

```powershell
./build/build.ps1 -CoreOnly
```

Se o Windows bloquear o script, use `powershell -ExecutionPolicy Bypass -File build/build.ps1 -CoreOnly`
(o mesmo vale para o comando com `-Game`, abaixo).

Para o pacote de um jogo é preciso ter o jogo instalado (as DLLs dele são usadas só como
referência de compilação e nunca são copiadas). Crie `local.props` na raiz, que o git ignora:

```xml
<Project>
  <PropertyGroup>
    <NineSolsPath>C:\caminho\para\Nine Sols</NineSolsPath>
  </PropertyGroup>
</Project>
```

```powershell
./build/build.ps1 -Game NineSols
```

O comando roda os testes, compila, monta o pacote no formato do Thunderstore/r2modman e
grava em `dist/` o ZIP, as notas da versão e `SHA256SUMS.txt`. O ZIP só recebe uma lista
fechada de arquivos e o script falha se encontrar dado da máquina dentro deles.

## Reexecutar um registro

O mod grava um registro local (`.jsonl`) com eventos, tempos relativos, efeito escolhido e
saída usada. Para ver em simulação o que aquele registro mandaria ao controle, inclusive com
ajustes diferentes:

```powershell
dotnet run --project tools/HapticReplay -c Release -- caminho\haptics-AAAAMMDD-HHMMSS.jsonl --compare
```

## O que nunca entra neste repositório

DLLs ou qualquer arquivo dos jogos, código descompilado, dados de háptica extraídos, saves,
tokens, registros pessoais e configurações de máquina. O `.gitignore` cobre os casos comuns;
o `build.ps1` confere o pacote.

## Documentação

- [Arquitetura e como ligar outro jogo](docs/arquitetura.md)
- [Nine Sols: caminho de saída, Steam Input e limites](docs/nine-sols-saida.md)
- [Nine Sols: validação](docs/validacao-nine-sols.md)
- [Publicação (primeira vez, GitHub e Thunderstore)](docs/publicacao.md)

## Licença

Copyright (C) 2026 phcastello. Software livre sob a **GNU GPL, somente a versão 3**
(`GPL-3.0-only`), sem nenhuma garantia; o texto completo está em [LICENSE](LICENSE). Vale para
todo o conteúdo deste repositório. Quem distribuir uma versão alterada precisa abrir o código dela
sob a mesma licença.

O jogo, o BepInEx, o HarmonyX e o Steamworks.NET têm licenças próprias e não são distribuídos aqui.

*English: license GPL-3.0-only, no warranty.*

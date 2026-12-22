# dualsense-mods

Mods de retorno tátil para o DualSense em jogos de PC, guiados por eventos reais do jogo.
Um núcleo pequeno e independente de jogo decide **o que** o controle faz; cada jogo tem um
adaptador próprio que só **observa** o jogo e entrega a saída ao controle.

*English: DualSense haptics mods for PC games. A small game-agnostic core turns game events
into controller output; each game has its own thin adapter. The installable ZIP of each mod is
in the Releases page, not in the green "Code" button (see [docs/publicacao.md](docs/publicacao.md)).*

| Jogo | Pacote | Estado |
|---|---|---|
| Nine Sols (Steam) | [`games/nine-sols`](games/nine-sols/package/README.md) | 0.1.0, veja [validação](docs/validacao-nine-sols.md) |

## Para quem só quer jogar

Baixe o arquivo `Autor-NomeDoMod-X.Y.Z.zip` da versão desejada e siga o guia que vem dentro
dele (`README.md`, em português e inglês). O botão **Source code** do GitHub baixa o
código-fonte, que **não** é instalável.

## Estrutura

```
src/core/DualSenseHaptics.Core/        núcleo: eventos -> padrões, prioridade, duração, cancelamento,
                                       alerta de vida, restauração. Não conhece jogo, Unity nem BepInEx.
src/core/DualSenseHaptics.Core.Tests/  testes com relógio e controle simulados
tools/HapticReplay/                    reexecuta em simulação um registro gravado pelo mod
games/<jogo>/src/                      adaptador do jogo (ganchos, saída, painel de demonstração)
games/<jogo>/package/                  o que vai no ZIP além das DLLs (manifesto, guia, ícone)
build/build.ps1                        um comando: testa, compila e empacota
docs/                                  arquitetura, validação, publicação, notas de versão
dist/                                  pacotes gerados (não versionado)
```

## Compilar

Requisito: SDK do .NET 10. O núcleo, os testes e a ferramenta de replay **não precisam de
nenhum arquivo de jogo**:

```powershell
./build/build.ps1 -CoreOnly
```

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

Ainda **não definida**. Enquanto [LICENCA-PENDENTE.md](LICENCA-PENDENTE.md) existir, o
código não deve ser publicado. A decisão precisa ser registrada lá antes da primeira publicação.

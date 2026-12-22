# Nine Sols: validação

Registro do que foi testado, com qual versão e com que evidência. Quatro coisas diferentes são
separadas de propósito, porque uma não prova a outra:

1. **Simulado**: o núcleo, com relógio e controle simulados, produz o efeito certo (testes automáticos).
2. **Jogo disparou**: o evento real aconteceu no jogo e foi visto pelo mod (registro local).
3. **Enviado ao controle**: a chamada de saída foi aceita pelo caminho real (registro local).
4. **Sentido**: o jogador confirmou com o controle na mão.

## Versões

| Item | Valor |
|---|---|
| Mod | 0.1.0 |
| Commit | `a2bf254` (etiqueta `nine-sols-v0.1.0`) |
| Pacote | `phcastello-NineSolsDualSense-0.1.0.zip` |
| SHA-256 do pacote | `9ed8224cef897f536c7e9945ae2745e53c6c190bf1893c94430cc4ed6ec0068b` |
| Instalador | `NineSolsDualSense-0.1.0-Setup.cmd` |
| SHA-256 do instalador | `b6993fd4f0aeb58313703cc00d7f01349eaf1ceb1d74122760ff097add429743` |
| Jogo | Nine Sols (Steam), build 21343987, `202512301623.bbde385f.0`, Unity 2022.3.62f3 |
| Carregador | BepInExPack 5.4.2305 |
| r2modman | 3.2.22 |
| Data | 22/12/2026 |

O mesmo commit, compilado em duas pastas diferentes, gera este mesmo SHA-256.

## Configuração do controle

- DualSense original, pareado com o Windows por Bluetooth, sem cabo.
- Steam Input ativado, com a cor da barra de luz definida na Steam.
- Nenhum driver, programa residente ou ajuste de Bluetooth foi adicionado.

## Mecanismo de saída

| Saída | Caminho |
|---|---|
| Vibração | o dispositivo do InControl que o próprio jogo usa (XInput emulado pela Steam) |
| Barra de luz | `ISteamInput::SetLEDColor`; devolução com a opção "restaurar padrão do usuário" |
| Gatilhos | `ISteamInput::SetDualSenseTriggerEffect` |

Detalhes, limites e alternativas descartadas: [nine-sols-saida.md](nine-sols-saida.md).

## Evidência por efeito

| Efeito | Simulado | Jogo disparou | Enviado ao controle | Sentido pelo jogador |
|---|---|---|---|---|
| Parry perfeito | sim | sim (4 na rodada 1, 4 na 2) | sim | sim (*) |
| Parry impreciso | sim | sim (2 e 12) | sim | sim (*) |
| Tentativa provavelmente atrasada | sim | sim (1 na rodada 2, confirmada pelo jogo) | sim | sim (*) |
| Dano recebido | sim | sim (9 e 12) | sim | sim (*) |
| Vida baixa (barra de luz) e devolução da cor | sim | sim (1 e 2) | sim, alerta e devolução | pendente: o jogador não comentou a luz |
| Ataque carregado (gatilho) | sim | não se aplica (o ataque não está em L2/R2) | sim, pela demonstração | pendente |
| Explosão de talismã | sim | sim (3 na rodada 2) | sim | sim (*) |
| Morte | sim | sim (1 e 1) | sim | sim (*) |
| Ressurreição | sim | sim (vida de volta após a cena) | sim (nenhum resíduo) | pendente |

(*) Confirmação geral, não efeito por efeito: depois da rodada 2 o jogador aprovou o conjunto, sem
comentar cada um.

"Pendente" quer dizer que **ainda não foi verificado**, não que falhou. Morte, talismã e ataque
carregado só mudam de estado se acontecerem naturalmente: a validação não pede para perder
progresso nem para liberar habilidades.

## Rodadas com o controle

**Rodada 1** (22/12/2026, afinação original). O controle foi achado pelo índice XInput que o jogo usa,
a interface de gatilhos respondeu e todas as chamadas foram aceitas. O jogador sentiu os efeitos na
demonstração, mas disse que muitos eram fracos e que a maioria não se percebia jogando. O registro
mostrou o motivo: os efeitos do mod eram mais fracos que a vibração do próprio jogo que eles
substituem. Em "milissegundos a plena força" (motor pesado / motor leve):

| | Vibração do jogo | Mod, afinação original | Mod, afinação nova (previsto) |
|---|---|---|---|
| Parry perfeito | 60 / 60 | 15 / 45 | cerca de 100 / 100 |
| Dano comum (22% da vida) | 400 / 400 | 143 / 79 | cerca de 360 / 320 |

A afinação foi refeita tomando a vibração do jogo como referência: parries acima dela, golpes a partir
de 25% da vida iguais a ela e golpes menores proporcionais à vida perdida (cerca de um quarto dela em um
golpe de 5%). Um teste automático fixa esses pisos.

**Rodada 2** (22/12/2026, afinação nova, pacote `c43652bb…`, 23 minutos). Todas as chamadas foram aceitas,
sem erros no registro. O jogador aprovou a intensidade. O sinal de atrasado e a explosão de talismã
aconteceram em jogo pela primeira vez.

O pacote desta página veio depois da rodada 2. Ele mantém as mesmas forças e durações e muda quatro coisas:
a tela de ajustes, a força por efeito (que começa em 100%), o que acontece quando dois efeitos se
sobrepõem e a forma de calcular a direção do golpe na tentativa atrasada (mesmo resultado previsto).
**Essas mudanças ainda não foram sentidas com o controle na mão.**

## Tela de ajustes (F7)

Conferida no jogo, no menu inicial, sem controle e sem carregar save, com o pacote anterior a este
(`5ab53df7…`). O código da tela não mudou desde então:

| Verificação | Resultado |
|---|---|
| Páginas, botões e controles deslizantes com o mouse | ok |
| Mudança salva no arquivo; "padrão" e "Voltar ao padrão" devolvem o valor | ok |
| Clique e tecla sobre o menu do jogo com a tela aberta | ignorados pelo jogo |
| O mesmo clique com a tela fechada | abre as opções do jogo |
| Arquivo editado à mão no mesmo instante em que a tela muda outro ajuste | as duas mudanças ficam |
| Testar sem controle | a tela avisa que não há controle |
| Testar com o controle, e abrir a tela durante uma partida | **pendente** |

## Testes sem controle

| Verificação | Resultado |
|---|---|
| Testes automáticos do núcleo | 1612 de 1612, nenhum pulado |
| Núcleo, testes e replay compilam sem nenhum arquivo do jogo | sim (`build.ps1 -CoreOnly`) |
| Compilação do adaptador | sem avisos nem erros |
| O jogo abre, fica respondendo e fecha com o mod, sem controle | sim, sem erros no registro do BepInEx |
| Ganchos encontrados nesta versão do jogo | 14 de 14 |
| Saves antes e depois | idênticos (mesmo SHA-256) |

Os testes automáticos cobrem cada evento e os casos negativos: parry duplicado e consecutivo,
dano simultâneo, golpe não aparável, direção errada, golpes encadeados, cancelamento do
talismã, recuperação de vida, morte e ressurreição, pausa, perda de foco, reconexão, saída que
recusa ou atrasa comandos, quadros longos, relógio irregular e devolução de cor e gatilhos.

## Instalação, atualização e remoção (r2modman)

Feito em um perfil novo, com os ZIPs intactos.

| Passo | Resultado |
|---|---|
| Perfil novo criado e aberto | ok |
| BepInExPack 5.4.2305 instalado pela aba *Online* | ok |
| *Import local mod* com um pacote anterior: nome, autor e versão preenchidos sozinhos | ok, arquivos idênticos aos do ZIP |
| *Start modded* com o pacote anterior | o jogo abriu e fechou, sem erros |
| Atualização: *Import local mod* com o pacote desta página, por cima | ok, ajuste mudado antes foi preservado |
| *Start modded* com o pacote desta página | 14 de 14 ganchos, sem erros, ajuste ainda presente |
| *Uninstall* | pasta do mod removida; configuração e registros ficam no perfil |

Observações do r2modman 3.2.22:

- o autor é lido do nome do arquivo: um ZIP renomeado é instalado com autor *Unknown*;
- a importação local não puxa dependências e o botão *Download dependency* não encontra o
  BepInExPack; ele precisa ser instalado pela aba *Online*;
- *Start modded* copia três arquivos do carregador para a pasta do jogo (`winhttp.dll`,
  `doorstop_config.ini`, `.doorstop_version`) e não os remove; com eles o jogo continua abrindo
  sem mod pela Steam.

## Instalador de dois cliques

**No jogo de verdade** (22/12/2026), com a pasta como a Steam a deixa, sem nada ao lado do instalador e com o
arquivo exato desta página:

| Passo | Resultado |
|---|---|
| Abrir sem nenhum argumento | achou o jogo pela Steam, baixou os dois pacotes, conferiu e instalou |
| Abrir o jogo pela Steam, só isso | 14 de 14 ganchos, sem erros |
| *Desligar os mods* e abrir pela Steam | o jogo abriu e o BepInEx não carregou |
| *Ligar os mods de novo* | o ajuste do carregador voltou ao que era |
| *Remover*, apagando os ajustes | pasta do jogo sem nenhuma diferença em relação à de antes (941 arquivos: nome, tamanho e data) |
| Abrir pela Steam depois de remover | o jogo abriu sem mod |
| Saves antes e depois | idênticos (mesmo SHA-256) |

**Em pastas de teste**, 137 conferências sem falha, com a política de scripts padrão do Windows (`Restricted`):
quem já usa outros mods, sobras do r2modman, `winhttp.dll` de outro programa, arquivos somente leitura ou em
uso, instalação e remoção interrompidas, carregador danificado, DLL apagada pelo antivírus logo depois de
instalada, sem internet, pacote adulterado, jogo aberto, bibliotecas da Steam em outros discos e caminhos com
espaços, acentos e símbolos.

**Não verificado:** os avisos do navegador e do Windows para um arquivo baixado, Windows 10, outros
computadores, outros antivírus além do Windows Defender e discos exFAT.

## Como devolver tudo

Quem usou o instalador só precisa abri-lo de novo e escolher *Desligar os mods* ou *Remover*. À mão:

1. **Só parar**: feche a tela de ajustes (F7) ou use `Enabled = false` na configuração. A vibração para, a
   cor volta à da Steam e os gatilhos são liberados na hora.
2. **Remover o mod**: apague `BepInEx/plugins/NineSolsDualSense/` (manual) ou desinstale no r2modman.
3. **Remover também o carregador**: apague `winhttp.dll`, `doorstop_config.ini`,
   `.doorstop_version` e a pasta `BepInEx` ao lado do `NineSols.exe`.
4. Se um gatilho ficar com resistência depois de um encerramento forçado do jogo, desligue e
   religue o controle.

Nenhuma DLL original do jogo é substituída, então não há arquivo do jogo a restaurar.

## Como repetir

```powershell
./build/build.ps1 -Game NineSols
```

Para reexecutar em simulação um registro gravado durante o jogo:

```powershell
dotnet run --project tools/HapticReplay -c Release -- caminho\haptics-AAAAMMDD-HHMMSS.jsonl --compare
```

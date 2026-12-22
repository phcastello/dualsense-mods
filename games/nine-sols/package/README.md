# Nine Sols DualSense

DualSense feedback for **Nine Sols** (Steam), driven by what really happens in the game.
Works over **Bluetooth** with **Steam Input** left on: your lightbar colour and your button layout stay as they are, and the game's own vibration is kept for everything the mod has no effect for.

*Português logo abaixo.*

| Game event | What you feel |
|---|---|
| Perfect parry | One short, dry pulse |
| Imprecise parry | A longer, grainy vibration |
| Probably-late parry attempt | Two short, separate pulses (only when the evidence is clear) |
| Damage taken | Impact proportional to the health really lost |
| Low health | Only the lightbar pulses red like a heartbeat; your Steam colour returns on recovery |
| Charged attack | Progressive resistance on L2/R2, only if the attack is bound to that trigger |
| Talisman explosion | Rising vibration while preparing, impact on the detonation |
| Death / revival | A short fading vibration / everything cleared |

It does not change difficulty, timing windows, damage, progression, achievements or inputs.

## Install

**With r2modman (recommended)**

1. In r2modman choose **Nine Sols** and a profile.
2. In **Online**, install **BepInExPack** (by BepInEx). A locally imported mod does not pull dependencies by itself, and the **Download dependency** button on the mod card answers "could not be found" in r2modman 3.2.22: use the Online tab.
3. **Settings → Profile → Import local mod** and pick the downloaded ZIP as it is (do not unzip it).
4. **Start modded**.

To update, import the newer ZIP the same way; your settings are kept.

**By hand**

1. Download *BepInExPack* for Nine Sols from Thunderstore and copy the **contents** of its `BepInExPack` folder next to `NineSols.exe`.
2. Unzip this mod into `BepInEx/plugins/NineSolsDualSense/`.
3. Start the game from Steam as usual.

## Use

- Keep Steam Input enabled for the game and connect the controller as you always do.
- **F7** opens the settings window. Each effect has its own page: turn it on or off, set its strength and length with the mouse, and press **Test** (or **F9**) to feel it at once. The first page has the overall strength, with shortcuts from soft to strong. **Show fine adjustments** adds the details, such as each motor on its own. Every page can go back to its default.
- Changes apply at once and are saved. **F10**/**F6** test the next/previous effect, **F11** tests them all in sequence, **F4** stops, **F7** or **Esc** closes (which also stops everything). Tests are simulated; your save is not touched.
- While the window is open the game gets no input, so a click never becomes an attack. The game is not paused by it: open it from the pause menu or the title screen.
- **Charged attack on a trigger:** the game ships with the attack on a face button, and this mod never rebinds anything. To feel the resistance, bind the attack to L2 or R2 in the game's own controls menu. If you moved it inside Steam Input instead, set `TriggerSide` to `L2` or `R2` in the config.
- The window writes to `BepInEx/config/phcastello.NineSolsDualSense.cfg`, which has a few more options and can also be edited by hand while the game runs. Updates keep it. To share your tuning, send that file to a friend.

## Undo

- r2modman: disable or uninstall the mod in the profile, or use **Start vanilla**. r2modman leaves three small loader files next to `NineSols.exe` (`winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`); with them the game still starts unmodded from Steam, and you can delete them for a spotless folder.
- By hand: delete `BepInEx/plugins/NineSolsDualSense/`. To remove the loader too, delete `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` and the `BepInEx` folder next to `NineSols.exe`.
- Uninstalling keeps your settings and the local logs. For nothing at all to remain, also delete `BepInEx/config/phcastello.NineSolsDualSense.cfg` and the `BepInEx/NineSolsDualSense` folder (inside the r2modman profile, or next to `NineSols.exe` for a manual install).
- Setting `Enabled = false` in the config turns the mod off without removing it. Nothing is installed outside the game/profile folder: no driver, no service, no change to Bluetooth or Steam settings.

## If something is off

- The settings window (F7) shows which controller the game sees, whether Steam Input answered, and whether the triggers are available.
- `BepInEx/LogOutput.log` has one line when the mod loads, listing the hooks that were found.
- `BepInEx/NineSolsDualSense/haptics-*.jsonl` is a local event log (events, relative times, chosen effect, output, errors, which may include a file path). The only input it records is the moment parry is pressed (needed for the "late" signal); no other key or button, no screen or audio, no device identifiers. Turn it off with `[12. Log] Enabled = false`.

## Known limits

- The "late" signal is a cautious guess: it only fires when a parryable attack lands and parry is pressed right after, with nothing else going on. Ambiguous cases stay silent. The game keeps a parry press for half a second and may still use it against the next hit, so the two pulses come about half a second after the press, once the game has dropped it unused; they never come if that press ends up parrying something. `[5. LateParry] WaitForGame = false` plays them right away instead. Turn the signal off under `[5. LateParry]`.
- Lightbar and adaptive triggers go through Steam Input. Without it (or with a non-PlayStation controller) you still get the vibration effects.
- Built and checked against the Steam build current in December 2026. After a game update a hook may be missing; the mod then skips that effect and says so in the log.

## License and source

- Copyright (C) 2026 phcastello. Free software under the **GPL-3.0** (version 3 only), without any warranty; the full text is in `LICENSE`. You may use, change and share it; if you share a changed version, share its source under the same license.
- Source code: https://github.com/phcastello/dualsense-mods

---

# Português

Retorno tátil do DualSense no **Nine Sols** (Steam), guiado pelo que realmente acontece no jogo.
Funciona por **Bluetooth** com o **Steam Input** ligado: a cor da barra de luz e o seu mapeamento de botões continuam como estão, e a vibração do próprio jogo é mantida em tudo que não tem efeito do mod.

| Evento do jogo | O que você sente |
|---|---|
| Parry perfeito | Um pulso curto e seco |
| Parry impreciso | Vibração mais longa e granulada |
| Tentativa provavelmente atrasada | Dois pulsos curtos e separados (só quando a evidência é clara) |
| Dano recebido | Impacto proporcional à vida realmente perdida |
| Vida baixa | Só a barra de luz pulsa em vermelho, como batimentos; a cor da Steam volta ao recuperar |
| Ataque carregado | Resistência progressiva em L2/R2, somente se o ataque estiver nesse gatilho |
| Explosão de talismã | Vibração crescente na preparação, impacto na detonação |
| Morte / ressurreição | Vibração curta que diminui / tudo é encerrado |

Não altera dificuldade, janelas de tempo, dano, progressão, conquistas nem comandos.

## Instalar

**Com o r2modman (recomendado)**

1. No r2modman escolha **Nine Sols** e um perfil.
2. Em **Online**, instale o **BepInExPack** (de BepInEx). Um mod importado localmente não puxa dependências sozinho, e o botão **Download dependency** do cartão do mod responde "could not be found" no r2modman 3.2.22: use a aba Online.
3. **Settings → Profile → Import local mod** e selecione o ZIP baixado, intacto (não descompacte).
4. **Start modded**.

Para atualizar, importe o ZIP mais novo do mesmo jeito; os seus ajustes são mantidos.

**Manualmente**

1. Baixe o *BepInExPack* do Nine Sols no Thunderstore e copie o **conteúdo** da pasta `BepInExPack` para junto do `NineSols.exe`.
2. Descompacte este mod em `BepInEx/plugins/NineSolsDualSense/`.
3. Abra o jogo pela Steam normalmente.

## Usar

- Mantenha o Steam Input ativado para o jogo e conecte o controle como sempre.
- **F7** abre a tela de ajustes. Cada efeito tem a sua página: ligue ou desligue, ajuste força e duração com o mouse e aperte **Testar** (ou **F9**) para sentir na hora. A primeira página tem a força geral, com atalhos de suave a forte. **Mostrar ajustes finos** traz os detalhes, como cada motor separado. Toda página pode voltar ao padrão.
- Os ajustes valem na hora e ficam salvos. **F10**/**F6** testam o próximo/anterior, **F11** testa todos em sequência, **F4** para, **F7** ou **Esc** fecha (e também para tudo). Os testes são simulados; o seu save não é tocado.
- Com a tela aberta o jogo não recebe comandos, então um clique nunca vira ataque. Ela não pausa o jogo: abra pelo menu de pausa ou pela tela inicial.
- **Ataque carregado no gatilho:** o jogo vem com o ataque num botão comum, e este mod nunca remapeia nada. Para sentir a resistência, coloque o ataque em L2 ou R2 no menu de controles do próprio jogo. Se você trocou pelo Steam Input, defina `TriggerSide` como `L2` ou `R2` na configuração.
- A tela grava em `BepInEx/config/phcastello.NineSolsDualSense.cfg`, que tem algumas opções a mais e também pode ser editado à mão com o jogo aberto. Atualizações preservam o arquivo. Para passar a sua regulagem a um amigo, mande esse arquivo.

## Desfazer

- r2modman: desative ou desinstale o mod no perfil, ou use **Start vanilla**. O r2modman deixa três arquivos pequenos do carregador ao lado do `NineSols.exe` (`winhttp.dll`, `doorstop_config.ini`, `.doorstop_version`); com eles o jogo continua abrindo sem mod pela Steam, e você pode apagá-los para deixar a pasta como era.
- Manual: apague `BepInEx/plugins/NineSolsDualSense/`. Para remover também o carregador, apague `winhttp.dll`, `doorstop_config.ini`, `.doorstop_version` e a pasta `BepInEx` ao lado do `NineSols.exe`.
- A desinstalação mantém os seus ajustes e os registros locais. Para não sobrar nada, apague também `BepInEx/config/phcastello.NineSolsDualSense.cfg` e a pasta `BepInEx/NineSolsDualSense` (dentro do perfil do r2modman, ou ao lado do `NineSols.exe` na instalação manual).
- `Enabled = false` na configuração desliga o mod sem removê-lo. Nada é instalado fora da pasta do jogo/perfil: nenhum driver, nenhum serviço, nenhuma mudança no Bluetooth ou na Steam.

## Se algo estiver estranho

- A tela de ajustes (F7) mostra qual controle o jogo enxerga, se o Steam Input respondeu e se os gatilhos estão disponíveis.
- `BepInEx/LogOutput.log` tem uma linha quando o mod carrega, com os ganchos encontrados.
- `BepInEx/NineSolsDualSense/haptics-*.jsonl` é um registro local (eventos, tempos relativos, efeito escolhido, saída, erros, que podem conter um caminho de arquivo). O único comando registrado é o instante em que o parry é apertado (necessário para o sinal de "atrasado"); nenhuma outra tecla ou botão, nem tela, áudio ou identificadores do aparelho. Desligue com `[12. Log] Enabled = false`.

## Limitações conhecidas

- O sinal de "atrasado" é uma estimativa cautelosa: só dispara quando um ataque aparável acerta e o parry é apertado logo em seguida, sem mais nada acontecendo. Casos ambíguos ficam em silêncio. O jogo guarda o aperto do parry por meio segundo e ainda pode usá-lo contra o golpe seguinte; por isso os dois pulsos chegam cerca de meio segundo depois do aperto, quando o jogo o descarta sem usar, e nunca chegam se aquele aperto acabar aparando algo. `[5. LateParry] WaitForGame = false` faz tocar na hora. Desligue o sinal em `[5. LateParry]`.
- Barra de luz e gatilhos adaptáveis passam pelo Steam Input. Sem ele (ou com um controle que não seja PlayStation) os efeitos de vibração continuam funcionando.
- Compilado e conferido com a versão da Steam de dezembro de 2026. Depois de uma atualização do jogo um gancho pode faltar; o mod então pula aquele efeito e avisa no log.

## Licença e código-fonte

- Copyright (C) 2026 phcastello. Software livre sob a **GPL-3.0** (somente a versão 3), sem nenhuma garantia; o texto completo está em `LICENSE`. Você pode usar, alterar e compartilhar; se compartilhar uma versão alterada, compartilhe o código dela sob a mesma licença.
- Código-fonte: https://github.com/phcastello/dualsense-mods

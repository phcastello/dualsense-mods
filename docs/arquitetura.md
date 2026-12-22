# Arquitetura

## Duas camadas

```
 jogo ──(ganchos, só leitura)──▶ ADAPTADOR ──HapticEvent──▶ NÚCLEO ──IHapticOutput──▶ controle
                                  do jogo                  (decide)      (adaptador entrega)
```

**Núcleo** (`src/core/DualSenseHaptics.Core`, `netstandard2.0`, sem dependências). Não conhece
Nine Sols, Unity, BepInEx nem Steam. Recebe eventos e devolve chamadas de saída. É ele que decide:

- qual padrão cada evento produz (pulso seco, vibração texturizada, dois pulsos, impacto
  proporcional, rampa, decaimento);
- **prioridade e exclusividade**: há um único emissor de vibração; o efeito de maior prioridade
  toca sozinho, nada é somado (morte > tentativa atrasada > parry > detonação > dano >
  preparação do talismã > vibração original do jogo). Só há convivência com a
  rampa contínua da preparação e com os pulsos de dano contínuo (veneno, fogo): a vibração original
  do jogo é sentida por cima deles, e em cada motor vale o maior dos dois valores, nunca a soma. Do jogo vale sempre o último pedido: um
  pedido novo encerra o anterior mesmo quando ele próprio é substituído por um efeito do mod;
- **duração**: todo comando tem limite de tempo e termina com um zero confirmado;
- **cancelamento**: duplicatas, eventos coalescidos, interrupção do talismã, morte limpando tudo;
- **alerta de vida** com histerese (entra em 25%, sai acima de 30%, configurável) usando só a
  barra de luz, e a **restauração** da cor do usuário;
- **suspensão**: pausa, perda de foco, troca de cena, desconexão, desativação e saída zeram
  vibração, luz temporária e resistência; na volta o estado é recalculado a partir da vida
  real e nenhum pulso antigo é reproduzido.

Tempo e saída são substituíveis: `IHapticClock` e `IHapticOutput`. Os testes usam
`ManualClock` e `RecordingOutput`; o jogo usa um relógio de `Stopwatch` e a saída real.
Dentro do motor o tempo nunca anda para trás: um relógio que recua é continuado de onde estava.
O núcleo nunca espera nem bloqueia: tudo acontece dentro de `Submit` e `Tick`, que retornam na hora.

**Adaptador** (`games/<jogo>/src`). Só faz três coisas:

1. **observa** o jogo com ganchos de leitura e transforma o que viu em `HapticEvent`;
2. chama `engine.Tick()` a cada quadro e avisa suspensões (pausa, foco, cena, controle);
3. implementa `IHapticOutput`, isto é, entrega vibração, cor e resistência ao controle pelo
   caminho que aquele jogo oferece.

Ele não altera janelas de precisão, dano, movimento, progressão, conquistas nem comandos.

## Arquivos do núcleo

| Arquivo | Papel |
|---|---|
| `Abstractions.cs` | `IHapticClock`, `IHapticOutput`, `OutputStatus`, `SuspendReason` |
| `HapticEvent.cs` | o vocabulário de eventos (`HapticEventKind`) e os construtores |
| `HapticSettings.cs` | todos os ajustes, com valores padrão e saneamento |
| `RumblePattern.cs` | geradores dos padrões de vibração |
| `Detectors.cs` | heurística de "tentativa provavelmente atrasada" |
| `HapticEngine.cs` | o motor: fila de efeitos, prioridade, vida, luz, gatilhos, suspensão |
| `HapticLog.cs` | registro em JSON por linha (sem relógio absoluto nem identificadores do aparelho) |
| `Demo.cs` | demonstração: eventos simulados pelos mesmos geradores e pela mesma saída |
| `Replay.cs`, `Simulation.cs` | reexecução de um registro e peças de simulação |

## Isolamento do que depende do jogo

No adaptador do Nine Sols, o que depende da versão do jogo ou do Steamworks fica em lugares
separados, para que uma atualização quebre o mínimo possível:

| Pasta/arquivo | Depende de |
|---|---|
| `Game/CombatHooks.cs`, `Game/AbilityTrackers.cs`, `Game/GameState.cs` | classes do jogo (parry, vida, morte, talismã, carga) |
| `Game/RumbleHooks.cs`, `Output/GameRumble.cs` | caminho de vibração do jogo (InControl) |
| `Output/SteamInputBridge.cs` | Steamworks.NET e a interface ISteamInput do cliente Steam |
| `Output/GameOutput.cs` | junta os dois caminhos atrás de `IHapticOutput` |
| `Panel/InputGuard.cs` | InControl e a interface do Unity: segura a entrada do jogo enquanto a tela de ajustes está aberta |
| `Panel/SettingsPanel.cs`, `Panel/SettingPages.cs` | BepInEx e Unity: a tela de ajustes e o que aparece em cada página |
| `Plugin.cs`, `Mod.cs`, `ModConfig.cs` | BepInEx e Unity |

Cada gancho é aplicado separadamente. Se o jogo mudar e um alvo sumir, aquele efeito fica
inativo, o restante continua e o registro diz qual gancho faltou.

## Como outro jogo informa perda de vida

O exemplo abaixo é tudo o que um segundo jogo precisa para ter o impacto de dano e o alerta de
vida baixa. A versão compilável dele é o teste
`ExampleOtherGameTests`, que roda junto com os demais; `MyGame` é um nome fictício.

```csharp
using DualSenseHaptics.Core;

// 1. Uma saída: como ESTE jogo fala com o controle. Aqui, só vibração.
sealed class MyGameOutput : IHapticOutput
{
    public string Name => "my-game";
    public OutputCapabilities Capabilities => OutputCapabilities.Rumble;

    public OutputStatus SetRumble(float low, float high)
    {
        MyGame.Gamepad.SetMotors(low, high);      // chamada do próprio jogo/biblioteca
        return OutputStatus.Sent;
    }

    // O que o jogo não oferece responde Unsupported; o núcleo simplesmente não usa.
    public OutputStatus SetLightbar(byte r, byte g, byte b) => OutputStatus.Unsupported;
    public OutputStatus RestoreLightbar() => OutputStatus.Unsupported;
    public OutputStatus SetTriggerResistance(TriggerSide side, float start, float strength) => OutputStatus.Unsupported;
    public OutputStatus ClearTrigger(TriggerSide side) => OutputStatus.Unsupported;
}

// 2. Um motor para a sessão.
var engine = new HapticEngine(new StopwatchClock(), new MyGameOutput(), new HapticSettings());

// 3. No gancho em que o jogo aplica dano (depois de aplicar):
void OnPlayerDamaged(float healthBefore, float healthAfter, float maxHealth)
{
    float lost = healthBefore - healthAfter;
    if (lost > 0f)
        engine.Submit(HapticEvent.Damage(lost, healthAfter, maxHealth));
}

// 4. Quando a vida muda por outro motivo (cura, início de fase):
void OnHealthChanged(float current, float max) => engine.Submit(HapticEvent.Health(current, max));

// 5. Uma vez por quadro, e nos momentos em que tudo deve calar:
void OnFrame() => engine.Tick();
void OnPause() => engine.Submit(HapticEvent.Suspend(SuspendReason.Paused));
void OnUnpause(float current, float max) => engine.Submit(HapticEvent.Resume(current, max));
void OnQuit() => engine.Shutdown(SuspendReason.Quit);
```

Com isso o núcleo já entrega: impacto proporcional à vida perdida com teto de intensidade,
junção de golpes simultâneos, descarte de duplicatas, fim garantido de cada comando e
silêncio em pausa/saída. Se a saída também souber trocar a cor (`Capabilities` com `Lightbar`),
o alerta de vida baixa passa a funcionar sem mais nenhuma linha.

Os demais eventos (`ParryPerfect`, `ParryImprecise`, `ParryableImpact` + `ParryPressed`,
`ChargeProgress`, `TalismanPrepare`/`Detonated`/`Cancelled`, `Death`, `Revive`, `NativeRumble`)
seguem o mesmo molde: o adaptador diz o que aconteceu, o núcleo decide o que o controle faz.

### Jogos que guardam o aperto do parry

A tentativa atrasada é deduzida de `ParryableImpact` seguido de `ParryPressed`. Em jogos com
*input buffer*, aquele aperto ainda pode aparar o golpe seguinte, e o sinal sairia cedo demais.
Para esses jogos existe um evento opcional:

| Evento | Quando enviar |
|---|---|
| `ParryPressStatus(Held)` | o jogo passou a guardar um aperto (antes do `ParryPressed` do mesmo quadro) |
| `ParryPressStatus(Unused)` | o jogo descartou o aperto sem usá-lo |
| `ParryPressStatus(Used)` | o jogo usou o aperto, ou o adaptador deixou de acompanhá-lo |

Envie só as mudanças. Enquanto o aperto está guardado o veredito espera; só `Unused` libera os
dois pulsos, e um parry, outro impacto, dano com o identificador de outro golpe, a morte ou
`Used` os cancelam. Dano sem identificador (veneno, fogo) não cancela. Um adaptador que não envia esse evento continua com o comportamento imediato, ou com a espera fixa de `ConfirmMs`.

## Registro e reexecução

`JsonlHapticLog` grava uma linha JSON por acontecimento: tipo (`session`, `event`, `effect`,
`output`, `state`, `error`), tempo relativo ao início da sessão, nome, estado da saída. O único
comando registrado é o instante do parry (`ParryPressed`). Dentro do arquivo não há relógio absoluto (a data e a hora locais do início estão no nome dele), outras
teclas, tela, áudio nem identificador do aparelho. `tools/HapticReplay`
lê esse arquivo, reenvia os eventos a um motor novo com relógio simulado e mostra o que
chegaria ao controle; `--set Secao.Campo=valor` permite testar ajustes sem abrir o jogo.

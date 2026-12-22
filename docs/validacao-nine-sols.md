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
| Commit | `2b16ea8` |
| Pacote | `phcastello-NineSolsDualSense-0.1.0.zip` |
| SHA-256 do pacote | `6a598212131d1e749ca6e63523791d0de550f8d1e683f656e52f87cd92553841` |
| Jogo | Nine Sols (Steam), build 21343987, `202512301623.bbde385f.0`, Unity 2022.3.62f3 |
| Carregador | BepInExPack 5.4.2305 |
| r2modman | 3.2.22 |
| Data | 22/12/2026 |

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
| Parry perfeito | sim | sim (4 vezes) | sim | rodada 2 |
| Parry impreciso | sim | sim (2 vezes) | sim | rodada 2 |
| Tentativa provavelmente atrasada | sim | ainda não (1 caso, descartado: aperto no mesmo instante do golpe) | sim, pela demonstração | rodada 2 |
| Dano recebido | sim | sim (9 vezes) | sim | rodada 2 |
| Vida baixa (barra de luz) e devolução da cor | sim | sim (1 vez) | sim, alerta e devolução | pendente |
| Ataque carregado (gatilho) | sim | não se aplica (o ataque não está em L2/R2) | sim, pela demonstração | pendente |
| Explosão de talismã | sim | ainda não | sim, pela demonstração | rodada 2 |
| Morte | sim | sim (1 vez) | sim | rodada 2 |
| Ressurreição | sim | sim (vida de volta após a cena) | sim (nenhum resíduo) | pendente |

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
| Dano comum (22% da vida) | 400 / 400 | 143 / 79 | cerca de 360 / 330 |

A afinação foi refeita com a vibração do jogo como piso, e um teste automático impede que ela volte
a ficar abaixo disso.

**Rodada 2**: pendente, com a afinação nova.

## Testes sem controle

| Verificação | Resultado |
|---|---|
| Testes automáticos do núcleo | 1565 de 1565, nenhum pulado |
| Núcleo, testes e replay compilam sem nenhum arquivo do jogo | sim (`build.ps1 -CoreOnly`) |
| Compilação do adaptador | sem avisos nem erros |
| O jogo abre, fica respondendo e fecha com o mod, sem controle | sim, sem erros no registro do BepInEx |
| Ganchos encontrados nesta versão do jogo | 13 de 13 |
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
| *Start modded* com o pacote desta página | 13 de 13 ganchos, sem erros, ajuste ainda presente |
| *Uninstall* | pasta do mod removida; configuração e registros ficam no perfil |

Observações do r2modman 3.2.22:

- a importação local não puxa dependências e o botão *Download dependency* não encontra o
  BepInExPack; ele precisa ser instalado pela aba *Online*;
- *Start modded* copia três arquivos do carregador para a pasta do jogo (`winhttp.dll`,
  `doorstop_config.ini`, `.doorstop_version`) e não os remove; com eles o jogo continua abrindo
  sem mod pela Steam.

## Como devolver tudo

1. **Só parar**: feche o painel (F7) ou use `Enabled = false` na configuração. A vibração para, a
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

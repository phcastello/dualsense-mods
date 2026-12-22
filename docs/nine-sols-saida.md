# Nine Sols: caminho de saída, Steam Input e limites

Este documento registra **por onde** cada efeito chega ao controle, o que foi conferido e o
que ficou de fora. Vale para o Nine Sols da Steam, build 21343987
(`202512301623.bbde385f.0`), DualSense por Bluetooth com Steam Input ativado.

## O que o jogo já faz

- O jogo lê o controle pela biblioteca InControl. Com o Steam Input ativado, o DualSense
  aparece para o jogo como um controle XInput emulado pela Steam.
- A vibração do jogo nasce em um único ponto (`PlayerInputBinder.Vibrate`), passa pelas
  regras do próprio jogo (opção de vibração, último dispositivo usado) e termina em uma
  escrita no dispositivo do InControl. A Steam traduz essa vibração XInput para os motores do
  DualSense, inclusive por Bluetooth.
- O jogo inicia a Steam (`SteamAPI.Init`), mas **nunca** usa a interface `ISteamInput`.
- Isso é **vibração programada** (dois motores com intensidade de 0 a 1). Não é o áudio háptico
  nativo do DualSense, que depende do canal de áudio USB do controle e não é usado aqui.

## Como o mod sai para o controle

| Saída | Caminho | Observação |
|---|---|---|
| Vibração | O mesmo dispositivo do InControl que o jogo usa | Um único emissor: enquanto o mod está ativo, a escrita final do jogo é desviada para o motor do mod, que a reproduz só onde não há efeito próprio. Nada é somado. Com o mod desativado ou suspenso, a vibração do jogo passa intacta. |
| Barra de luz | `ISteamInput::SetLEDColor` | Para devolver a cor usa-se a opção "restaurar padrão do usuário" da própria Steam: volta a cor que você configurou, não uma cor guardada pelo mod. |
| Gatilhos | `ISteamInput::SetDualSenseTriggerEffect` | A biblioteca Steamworks.NET que vem com o jogo (SDK 1.53a) é anterior a essa função. O mod a chama diretamente na interface do cliente Steam (posição 47 da tabela de `SteamInput006`), com proteção contra falha: se a chamada não existir ou der erro, o efeito de gatilho fica desligado e o resto segue. |

Detalhes que importam:

- O mod liga a interface com `SteamInput.Init` quando o jogo enxerga um controle e chama
  `SteamInput.RunFrame` cerca de 2 vezes por segundo. Ele **não** chama `SteamAPI.Init`,
  `SteamAPI.Shutdown`, `SteamAPI.RunCallbacks` nem `SteamInput.Shutdown`: a Steam não é
  reiniciada nem reconfigurada por cima do jogo.
- O controle é localizado pelo mesmo índice XInput que o jogo usa
  (`GetControllerForGamepadIndex`). O jogo lê controles pela biblioteca nativa do InControl, que dá
  esse índice só como texto e contando de 1 (`XInput::1` é o índice 0). Só controles PlayStation recebem cor e gatilho. Se a Steam
  não souber dizer quem está naquele índice, o controle PlayStation só é aceito quando é o
  **único** controle que ela informa; com outro controle ligado ao mesmo tempo, na dúvida, a luz
  e os gatilhos ficam como estão. O registro diz por qual regra o controle foi
  escolhido e em que índice o jogo o lê.
- LEDs de jogador, LED do microfone e qualquer coisa de carregamento não são tocados: as
  chamadas usadas não têm esses campos.
- Nenhuma tecla é remapeada. O ataque carregado só ganha resistência se o **jogo** disser que
  o ataque está em L2 ou R2 (ou se você indicar em `TriggerSide` que fez a troca no Steam Input).
- Não há driver, serviço residente, elevação, certificado nem alteração global. Tudo vive na
  pasta do jogo/perfil.
- Não há tráfego de rede nem UDP: nenhuma porta é aberta.

## Garantias de limpeza

Em pausa, perda de foco, troca de cena, desconexão do controle, desativação (`Enabled = false`)
e saída do jogo, o mod zera a vibração, devolve a cor à Steam e libera os gatilhos. Um zero
recusado é repetido a cada 100 ms até ser aceito (com limite); uma devolução de cor ou de
gatilho que falhar é tentada de novo na próxima oportunidade. Ao voltar, o estado é recalculado
a partir da vida real; pulsos antigos não são reproduzidos.

Se o jogo for encerrado à força (processo morto), o mod não tem chance de limpar. Nesse caso a
própria Steam devolve a cor quando o jogo fecha; um gatilho com resistência só é liberado
quando outro programa escrever no controle ou ao desligar e religar o controle.

## Conferido e não conferido

| Item | Situação |
|---|---|
| Assinaturas, posição da função de gatilho e formato dos parâmetros | Conferidos contra os cabeçalhos do SDK 1.55 a 1.65 e contra as DLLs instaladas |
| O jogo abre e fecha normalmente com o mod, sem controle | Conferido em execução real |
| Efeitos chegam ao controle (vibração, cor, gatilho) | Veja [validacao-nine-sols.md](validacao-nine-sols.md) |
| `SteamInput.Init` não perturba a emulação XInput | Veja a validação; se perturbar, `[3. SteamInput] Enabled = false` deixa só a vibração |

## Limites conhecidos

- **Tentativa atrasada** é uma inferência: só dispara quando um ataque aparável acerta e o
  parry é apertado logo depois, sem outro golpe por perto. Casos ambíguos, ataques não
  aparáveis, direção errada e golpes encadeados ficam em silêncio. Dano sozinho nunca dispara.
  O jogo guarda cada aperto de parry por 0,5 s (tempo de jogo) e pode usá-lo para aparar o
  golpe seguinte de uma sequência. Por isso o veredito espera o destino do aperto: os dois
  pulsos só tocam quando o jogo o descarta sem usar (cerca de meio segundo depois), e são
  cancelados se houver parry, outro impacto, dano de outro golpe ou qualquer uso daquele
  aperto (dano contínuo, como veneno, não cancela). Se a espera passar de
  `ConfirmMaxMs`, o sinal é abandonado. `WaitForGame = false` volta ao sinal imediato, com o
  custo de poder vir um parry logo depois dele numa sequência de golpes.
- **Preparação do talismã**: a rampa não tem acento próprio, então as vibrações curtas do
  próprio jogo (talismã grudando, nível de carga atingido) são sentidas por cima dela. Não há
  soma: em cada motor vale o maior dos dois valores naquele instante. A rampa segue o tempo do
  jogo desde o início real da preparação: pausar no meio não a faz recomeçar.
- **Ataque carregado**: de fábrica o ataque está em botão comum, então o efeito de gatilho
  começa inativo. Condição para ativar: mover o ataque para L2 ou R2 no menu de controles do jogo.
- **Sem Steam Input** (ou com controle que não seja PlayStation) restam os efeitos de vibração.
- **Atualizações do jogo** podem mover um gancho. O efeito correspondente fica inativo e o
  registro informa qual faltou.

## Alternativas avaliadas e descartadas

| Alternativa | Por que não |
|---|---|
| DSX | É pago; fora do combinado. |
| DualPulse (gratuito) | Seria um segundo programa escrevendo no controle: ele substitui a cor da Steam a cada escrita, pede para desligar o Steam Input por jogo e fica residente. Só acrescentaria os gatilhos, que já saem pela Steam. |
| Escrita HID direta por Bluetooth a partir do jogo | Possível sem driver, mas concorre com a Steam pelo mesmo relatório de saída (risco de cortar vibração e brigar pela cor) e deixa gatilho preso em caso de falha. Ficaria como opção futura, desligada por padrão, se a Steam deixasse de atender. |
| Áudio háptico nativo | Não disponível por Bluetooth por este caminho; exigiria cabo. |

# Target Keeper

Mod de script para Core Keeper **1.3.1**: mira automática e trava de alvo, com suporte a controle.
Reescrita do **AutoTarget** (jnielson9, GPL-3.0, https://github.com/jnielson9/corekeeper_mod_autotarget), sem Harmony e sem AssetBundle.

- **Mira automática**: enquanto você ataca com uma arma, a mira vai para o inimigo mais próximo.
- **Trava**: fixa um inimigo (anel dourado). A mira automática usa anel ciano.
- Só inimigos **hostis a você** são alvo. Pets, minions, invocações, animais de fazenda, bichinhos neutros e inimigos imunes ao dano no momento são ignorados.

Inspirado no AutoTarget de jnielson9 (GPL-3.0): a ideia de mira automática + trava de alvo + anéis vem de lá. O código aqui é novo: sem Harmony, outro mecanismo de mira, e filtros de alvo escritos a partir das regras do próprio jogo.

## O que mudou em relação ao AutoTarget

| Problema do original | Agora |
|---|---|
| Mirava em inimigo atrás da parede | Só considera inimigos **sem parede no meio** (o mesmo teste de parede que o jogo usa para os ataques dos monstros). `requireLineOfSight`. |
| O personagem ficava sempre virado para o inimigo e não conseguia quebrar blocos em outras direções | A mira só muda **enquanto o botão de ataque está pressionado** (`onlyWhileAttacking`) e **só com arma na mão** (`weaponsOnly`). Picareta, pá, enxada etc. e andar perto de parede mantêm a direção do jogo. |
| Travava em pets, animais de fazenda e criaturas neutras | Filtro baseado na regra do jogo para "quem é hostil" (ver abaixo). `onlyHostile`. |
| Trava ficava presa em inimigo fora de alcance ou atrás de parede | Trava solta depois de `lockLostSeconds` (1,5 s) sem enxergar o alvo. |
| Só funcionava com teclado e mouse (a trava dependia do cursor) | Controle: um botão (R3 por padrão). Toque = liga a mira / próximo alvo; segurar = solta. |
| Alcance fixo em 15, config só editável com o jogo fechado | Todas as opções em `cfg-*.json`, relidas a cada 5 s. |
| Exigia Harmony + "Elevated Permissions" | Sem Harmony, `skipSafetyChecks: false`. |

Novidades: prioridade por perigo (quem está te atacando primeiro), antecipação de alvos em movimento, alcance próprio para corpo a corpo, chefes primeiro, escolha de alvo preferindo a direção em que você mira (`directionBias`), alvo da mira automática estável (não alterna entre dois inimigos), feitiços e itens "mirar neste ponto" também vão para o alvo.

## Como usar

**Teclado e mouse**
- **F**: liga/desliga a mira automática.
- **T**: trava o inimigo sob o cursor; **T** de novo solta.

**Controle** (padrão: clicar o analógico direito, **R3**; mude em `gamepadButton`)
- Toque: mira automática desligada → liga. Ligada → trava o próximo inimigo (sentido horário em volta de você). Toque de novo troca para o seguinte.
- Segurar 0,5 s: solta a trava; sem trava, desliga a mira automática. Continuar segurando até 1,5 s desliga a mira automática mesmo com trava.
- Mexer o analógico direito por conta própria **pausa** a mira automática enquanto você mira (`stickOverridesAim`).
- Se R3 já tiver função no seu mapeamento, troque `gamepadButton` ou use `gamepadModifier` (ex.: `LeftBumper`). Com `debugLogging` ligado, o `Player.log` mostra cada botão que você aperta.

## Configuração

A maioria das opções também está no jogo, em **Opções > Interface > Target Keeper** (menu compartilhado `shared/ModOptionsMenu.cs`, copiado por `tools/sync-shared.ps1`). Teclas e botão do controle só pelos arquivos abaixo.

Um arquivo por opção, em `mods/TargetKeeper/` na pasta de saves do Core Keeper
(em geral `%USERPROFILE%\AppData\LocalLow\Pugstorm\Core Keeper\Steam\<seu id>\`), criados na primeira vez que o mod carrega.
Edite o `"value"`, por exemplo `cfg-targetingRange.json`. Relidos a cada 5 s: não precisa reiniciar o jogo.

| Arquivo `cfg-<campo>.json` | Padrão | O que faz |
|---|---|---|
| `autoAimAtStart` | false | Mira automática ligada ao iniciar. |
| `targetingRange` | 12 | Alcance em blocos (3 a 40). |
| `onlyHostile` | true | Só inimigos hostis a você. Desligado: qualquer criatura que você possa atacar (animais de fazenda e neutros também). |
| `dangerPriority` | 1 | Quem está lutando com você vem primeiro. 0 = só o mais próximo, 1 = leve, 2 = forte. Ordem: quem te acertou nos últimos 2 s, depois quem está perseguindo ou atacando, depois os parados. A distância e a direção da mira continuam contando. |
| `bossPriority` | false | Chefes antes dos lacaios. |
| `meleeRange` | 6 | Com arma corpo a corpo, a mira automática só escolhe inimigos até essa distância (0 = usa `targetingRange`). A trava manual continua valendo no alcance cheio. |
| `leadTarget` | true | Arcos, armas de fogo e arremesso miram **à frente** de inimigo em movimento. Automático: a antecipação cresce com a velocidade do inimigo (nenhuma abaixo de 0,5 bloco/s, total a partir de 1,5) e usa a velocidade real do projétil da arma, com no máximo 5 blocos. |
| `projectileSpeed` | 10 | Só vale até o mod ver o projétil real da arma (no 1º tiro); depois a velocidade é aprendida e guardada por arma. Não precisa mexer (4 a 60). |
| `requireLineOfSight` | true | Ignora inimigos atrás de parede. |
| `onlyWhileAttacking` | true | Só vira para o alvo enquanto o ataque está pressionado. |
| `weaponsOnly` | true | Só com arma (corpo a corpo, distância, raio, invocação, arremesso, feitiço). |
| `directionBias` | 1 | 0 = mais próximo; maior = prefere quem está na direção da mira (cursor, analógico ou para onde olha). 0 a 3. |
| `stickOverridesAim` | true | Controle: mexer o analógico direito pausa a mira automática. |
| `faceTarget` | true | O personagem também vira (golpes corpo a corpo acertam o alvo). |
| `lockLostSeconds` | 1.5 | Solta a trava depois de tanto tempo sem enxergar o alvo (0 a 30). |
| `highlight` | true | Anel de quatro arcos com contorno escuro no alvo. |
| `toggleKey` / `lockKey` | F / T | Teclas (nomes `KeyCode` do Unity, `None` desliga). |
| `gamepadButton` | RightStickButton | A B X Y LeftBumper RightBumper Back Start LeftStickButton RightStickButton DPadUp DPadDown DPadLeft DPadRight. Vazio desliga. |
| `gamepadModifier` | vazio | Botão que precisa estar segurado junto (acorde). |
| `debugLogging` | false | Escreve no `Player.log`. |

O `AutoTarget_config.json` do mod antigo não é usado.

## Quem precisa do mod

Só quem quer a mira. É 100% do lado do cliente (`requiredOn: 0`): a mira é enviada ao servidor como entrada do jogador, como se você tivesse mirado à mão. Não use junto com o AutoTarget original.

## Desenvolvimento

- Código: `mod/Scripts/TargetKeeperMod.cs` (o jogo compila o `.cs` ao carregar o mod).
- Checagem de compilação contra as DLLs do jogo (não gera o mod):

```powershell
dotnet build tools/Check.csproj
```

- O `Check.csproj` não pega a verificação de segurança do carregador: ela aparece no `Player.log` como "failed code security verification". Este mod usa `LineRenderer`/`Shader.Find` (anéis) e `Enum.TryParse` (teclas), que nenhum outro mod nosso usa. Já conferido no jogo 1.3.1: passa na verificação.
- Instalação local: copiar o conteúdo de `mod/` para `C:\Program Files (x86)\Steam\steamapps\common\Core Keeper\CoreKeeper_Data\StreamingAssets\Mods\TargetKeeper\`.

### Como funciona

- `SendClientInputSystem` (mundo cliente, último do `RunSimulationSystemGroup`) monta o `ClientInput` do jogador local a cada frame e o grava em `ClientInputData` (o que vai ao servidor), `ClientInputForLatestFrameCD` e `ClientInputHistoryCD`. O original corrigia isso com Harmony em `PlayerController.UpdateAim` e `SendClientInputSystem.CalculateDirection`.
- `TargetKeeperSystem` roda logo depois dele (`UpdateAfter`, mesmo grupo, `OrderLast`) e reescreve `aimDirection`, `targetingDirection`, `facingDirection` e `mouseOrJoystickWorldPoint` com a direção do alvo, só quando `ShouldRedirect` manda (ataque pressionado, arma na mão, sem mira manual no analógico).
- Prioridade por perigo: `PlayerRecentAttackersBuffer` (quem acertou o jogador nos últimos 2 s) e `IsInCombatCD.isInCombat` (o `IsInCombatSystem` do jogo marca como "em combate" quem está em Chase, MeleeAttack, RangeAttack etc.). Ambos são replicados ao cliente. Multiplica a pontuação do alvo (menor = escolhido antes).
- Antecipação: a velocidade do inimigo vem da posição medida entre varreduras, suavizada; o ponto de mira é calculado em duas iterações (`posição + velocidade × tempo de voo`). A velocidade do projétil é aprendida sozinha: no primeiro tiro com a arma, o mod lê a velocidade do projétil criado perto de você (guardada por arma); antes disso usa `projectileSpeed`. A antecipação é proporcional à velocidade do inimigo, então inimigo parado ou lento não puxa a mira.
- Linha de visão: `SinglePugMap.RaycastWalls(origem, direção, distância, out hit, TileAccessor)`, a mesma função de `LineOfSightUtility` e `AttackSystem`. Para a 0,5 bloco antes do inimigo, porque ele pode estar encostado na parede.
- Alvos: varredura de `Manager.memory.entityMonoLookUp` a cada 0,1 s. `IsValidTarget` usa as regras do jogo:
  - inimigo vivo: `EnemyCD`, vida > 0, `EntityDestroyedCD` desligado (`EntityUtility.EntityIsValidEnemyToDamage`);
  - nunca `PetCD`, `MinionCD`, `CattleCD`, `MountCD` ou `BreedToggleCD` (pets, invocações, gado, montarias e animais domesticáveis; o `BeamTargetUpdateSystem` também pula pet e minion);
  - você pode ferir: `FactionCD.CanAttack(jogador → alvo)`, a checagem do ataque do jogador;
  - é hostil: `FactionCD.CanAttack(alvo → jogador)`, a mesma que o `AttackPlayerSystem` faz antes de um monstro te acertar. Animais de fazenda e criaturas neutras falham aqui;
  - não está com `ImmuneToDamageCD = Immune`.
- Controle via Rewired: `PlayerInput.rewiredPlayer.controllers.Joysticks` e `IGamepadTemplate`, que dá nomes fixos aos botões em qualquer controle.
- Config: um arquivo por opção (`API.Config.Register` com `float`, `bool`, `string`), pelo mesmo motivo do Crafting Range.

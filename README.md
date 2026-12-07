# Target Keeper

Mod de script para Core Keeper **1.3.1**: mira automÃ¡tica e trava de alvo, com suporte a controle.
Reescrita do **AutoTarget** (jnielson9, GPL-3.0, https://github.com/jnielson9/corekeeper_mod_autotarget), sem Harmony e sem AssetBundle.

- **Mira automÃ¡tica**: enquanto vocÃª ataca com uma arma, a mira vai para o inimigo mais prÃ³ximo.
- **Trava**: fixa um inimigo (anel e seta dourados). A mira automÃ¡tica usa anel e seta ciano.
- SÃ³ inimigos **hostis a vocÃª** sÃ£o alvo. Pets, minions, invocaÃ§Ãµes, animais de fazenda, bichinhos neutros e inimigos imunes ao dano no momento sÃ£o ignorados.

Inspirado no AutoTarget de jnielson9 (GPL-3.0): a ideia de mira automÃ¡tica + trava de alvo + anÃ©is vem de lÃ¡. O cÃ³digo aqui Ã© novo: sem Harmony, outro mecanismo de mira, e filtros de alvo escritos a partir das regras do prÃ³prio jogo.

## O que mudou em relaÃ§Ã£o ao AutoTarget

| Problema do original | Agora |
|---|---|
| Mirava em inimigo atrÃ¡s da parede | SÃ³ considera inimigos **sem parede no meio** (o mesmo teste de parede que o jogo usa para os ataques dos monstros). `requireLineOfSight`. |
| O personagem ficava sempre virado para o inimigo e nÃ£o conseguia quebrar blocos em outras direÃ§Ãµes | A mira sÃ³ muda **enquanto o botÃ£o de ataque estÃ¡ pressionado** (`onlyWhileAttacking`) e **sÃ³ com arma na mÃ£o** (`weaponsOnly`). Picareta, pÃ¡, enxada etc. e andar perto de parede mantÃªm a direÃ§Ã£o do jogo. |
| Travava em pets, animais de fazenda e criaturas neutras | Filtro baseado na regra do jogo para "quem Ã© hostil" (ver abaixo). `onlyHostile`. |
| Trava ficava presa em inimigo fora de alcance ou atrÃ¡s de parede | Trava solta depois de `lockLostSeconds` (1,5 s) sem enxergar o alvo. |
| SÃ³ funcionava com teclado e mouse (a trava dependia do cursor) | Controle: um botÃ£o (R3 por padrÃ£o). Toque = liga a mira / prÃ³ximo alvo; segurar = solta. |
| Alcance fixo em 15, config sÃ³ editÃ¡vel com o jogo fechado | Todas as opÃ§Ãµes em `cfg-*.json`, relidas a cada 5 s. |
| Exigia Harmony + "Elevated Permissions" | Sem Harmony, `skipSafetyChecks: false`. |

Novidades: prioridade por perigo (quem estÃ¡ te atacando primeiro), antecipaÃ§Ã£o de alvos em movimento, alcance prÃ³prio para corpo a corpo, chefes primeiro, escolha de alvo preferindo a direÃ§Ã£o em que vocÃª mira (`directionBias`), alvo da mira automÃ¡tica estÃ¡vel (nÃ£o alterna entre dois inimigos), feitiÃ§os e itens "mirar neste ponto" tambÃ©m vÃ£o para o alvo.

## Como usar

**Teclado e mouse**
- **F**: liga/desliga a mira automÃ¡tica.
- **T**: trava o inimigo sob o cursor; **T** de novo solta.

**Controle** (padrÃ£o: clicar o analÃ³gico direito, **R3**; mude em `gamepadButton`)
- Toque: mira automÃ¡tica desligada â†’ liga. Ligada â†’ trava o prÃ³ximo inimigo (sentido horÃ¡rio em volta de vocÃª). Toque de novo troca para o seguinte.
- Segurar 0,5 s: solta a trava; sem trava, desliga a mira automÃ¡tica. Continuar segurando atÃ© 1,5 s desliga a mira automÃ¡tica mesmo com trava.
- Mexer o analÃ³gico direito por conta prÃ³pria **pausa** a mira automÃ¡tica enquanto vocÃª mira (`stickOverridesAim`).
- Se R3 jÃ¡ tiver funÃ§Ã£o no seu mapeamento, troque `gamepadButton` ou use `gamepadModifier` (ex.: `LeftBumper`). Com `debugLogging` ligado, o `Player.log` mostra cada botÃ£o que vocÃª aperta.

## ConfiguraÃ§Ã£o

A maioria das opÃ§Ãµes tambÃ©m estÃ¡ no jogo, em **OpÃ§Ãµes > Interface > Target Keeper** (menu compartilhado `shared/ModOptionsMenu.cs`, copiado por `tools/sync-shared.ps1`). Teclas e botÃ£o do controle sÃ³ pelos arquivos abaixo.

Um arquivo por opÃ§Ã£o, em `mods/TargetKeeper/` na pasta de saves do Core Keeper
(em geral `%USERPROFILE%\AppData\LocalLow\Pugstorm\Core Keeper\Steam\<seu id>\`), criados na primeira vez que o mod carrega.
Edite o `"value"`, por exemplo `cfg-targetingRange.json`. Relidos a cada 5 s: nÃ£o precisa reiniciar o jogo.

| Arquivo `cfg-<campo>.json` | PadrÃ£o | O que faz |
|---|---|---|
| `autoAimAtStart` | false | Mira automÃ¡tica ligada ao iniciar. |
| `targetingRange` | 12 | Alcance em blocos (3 a 40). |
| `onlyHostile` | true | SÃ³ inimigos hostis a vocÃª. Desligado: qualquer criatura que vocÃª possa atacar (animais de fazenda e neutros tambÃ©m). |
| `dangerPriority` | 1 | Quem estÃ¡ lutando com vocÃª vem primeiro. 0 = sÃ³ o mais prÃ³ximo, 1 = leve, 2 = forte. Ordem: quem te acertou nos Ãºltimos 2 s, depois quem estÃ¡ perseguindo ou atacando, depois os parados. A distÃ¢ncia e a direÃ§Ã£o da mira continuam contando. |
| `bossPriority` | false | Chefes antes dos lacaios. |
| `meleeRange` | 6 | Com arma corpo a corpo, a mira automÃ¡tica sÃ³ escolhe inimigos atÃ© essa distÃ¢ncia (0 = usa `targetingRange`). A trava manual continua valendo no alcance cheio. |
| `leadTarget` | true | Arcos, armas de fogo e arremesso miram **Ã  frente** de inimigo em movimento. AutomÃ¡tico: a antecipaÃ§Ã£o cresce com a velocidade do inimigo (nenhuma abaixo de 0,5 bloco/s, total a partir de 1,5) e usa a velocidade real do projÃ©til da arma, com no mÃ¡ximo 5 blocos. |
| `projectileSpeed` | 10 | SÃ³ vale atÃ© o mod ver o projÃ©til real da arma (no 1Âº tiro); depois a velocidade Ã© aprendida e guardada por arma. NÃ£o precisa mexer (4 a 60). |
| `requireLineOfSight` | true | Ignora inimigos atrÃ¡s de parede. |
| `onlyWhileAttacking` | true | SÃ³ vira para o alvo enquanto o ataque estÃ¡ pressionado. |
| `weaponsOnly` | true | SÃ³ com arma (corpo a corpo, distÃ¢ncia, raio, invocaÃ§Ã£o, arremesso, feitiÃ§o). |
| `directionBias` | 1 | 0 = mais prÃ³ximo; maior = prefere quem estÃ¡ na direÃ§Ã£o da mira (cursor, analÃ³gico ou para onde olha). 0 a 3. |
| `stickOverridesAim` | true | Controle: mexer o analÃ³gico direito pausa a mira automÃ¡tica. |
| `faceTarget` | true | O personagem tambÃ©m vira (golpes corpo a corpo acertam o alvo). |
| `lockLostSeconds` | 1.5 | Solta a trava depois de tanto tempo sem enxergar o alvo (0 a 30). |
| `highlight` | true | MarcaÃ§Ã£o no alvo: anel pixelado no chÃ£o e seta pulando sobre a cabeÃ§a. |
| `toggleKey` / `lockKey` | F / T | Teclas (nomes `KeyCode` do Unity, `None` desliga). |
| `gamepadButton` | RightStickButton | A B X Y LeftBumper RightBumper Back Start LeftStickButton RightStickButton DPadUp DPadDown DPadLeft DPadRight. Vazio desliga. |
| `gamepadModifier` | vazio | BotÃ£o que precisa estar segurado junto (acorde). |
| `debugLogging` | false | Escreve no `Player.log`. |

O `AutoTarget_config.json` do mod antigo nÃ£o Ã© usado.

## Quem precisa do mod

SÃ³ quem quer a mira. Ã‰ 100% do lado do cliente (`requiredOn: 0`): a mira Ã© enviada ao servidor como entrada do jogador, como se vocÃª tivesse mirado Ã  mÃ£o. NÃ£o use junto com o AutoTarget original.

## Desenvolvimento

- CÃ³digo: `mod/Scripts/TargetKeeperMod.cs` (o jogo compila o `.cs` ao carregar o mod).
- Checagem de compilaÃ§Ã£o contra as DLLs do jogo (nÃ£o gera o mod):

```powershell
dotnet build tools/Check.csproj
```

- O `Check.csproj` nÃ£o pega a verificaÃ§Ã£o de seguranÃ§a do carregador: ela aparece no `Player.log` como "failed code security verification". Este mod usa `LineRenderer`/`Shader.Find` (anÃ©is) e `Enum.TryParse` (teclas), que nenhum outro mod nosso usa: conferir na primeira carga.
- InstalaÃ§Ã£o local: copiar o conteÃºdo de `mod/` para `C:\Program Files (x86)\Steam\steamapps\common\Core Keeper\CoreKeeper_Data\StreamingAssets\Mods\TargetKeeper\`.

### Como funciona

- `SendClientInputSystem` (mundo cliente, Ãºltimo do `RunSimulationSystemGroup`) monta o `ClientInput` do jogador local a cada frame e o grava em `ClientInputData` (o que vai ao servidor), `ClientInputForLatestFrameCD` e `ClientInputHistoryCD`. O original corrigia isso com Harmony em `PlayerController.UpdateAim` e `SendClientInputSystem.CalculateDirection`.
- `TargetKeeperSystem` roda logo depois dele (`UpdateAfter`, mesmo grupo, `OrderLast`) e reescreve `aimDirection`, `targetingDirection`, `facingDirection` e `mouseOrJoystickWorldPoint` com a direÃ§Ã£o do alvo, sÃ³ quando `ShouldRedirect` manda (ataque pressionado, arma na mÃ£o, sem mira manual no analÃ³gico).
- Prioridade por perigo: `PlayerRecentAttackersBuffer` (quem acertou o jogador nos Ãºltimos 2 s) e `IsInCombatCD.isInCombat` (o `IsInCombatSystem` do jogo marca como "em combate" quem estÃ¡ em Chase, MeleeAttack, RangeAttack etc.). Ambos sÃ£o replicados ao cliente. Multiplica a pontuaÃ§Ã£o do alvo (menor = escolhido antes).
- AntecipaÃ§Ã£o: a velocidade do inimigo vem da posiÃ§Ã£o medida entre varreduras, suavizada; o ponto de mira Ã© calculado em duas iteraÃ§Ãµes (`posiÃ§Ã£o + velocidade Ã— tempo de voo`). A velocidade do projÃ©til Ã© aprendida sozinha: no primeiro tiro com a arma, o mod lÃª a velocidade do projÃ©til criado perto de vocÃª (guardada por arma); antes disso usa `projectileSpeed`. A antecipaÃ§Ã£o Ã© proporcional Ã  velocidade do inimigo, entÃ£o inimigo parado ou lento nÃ£o puxa a mira.
- Linha de visÃ£o: `SinglePugMap.RaycastWalls(origem, direÃ§Ã£o, distÃ¢ncia, out hit, TileAccessor)`, a mesma funÃ§Ã£o de `LineOfSightUtility` e `AttackSystem`. Para a 0,5 bloco antes do inimigo, porque ele pode estar encostado na parede.
- Alvos: varredura de `Manager.memory.entityMonoLookUp` a cada 0,1 s. `IsValidTarget` usa as regras do jogo:
  - inimigo vivo: `EnemyCD`, vida > 0, `EntityDestroyedCD` desligado (`EntityUtility.EntityIsValidEnemyToDamage`);
  - nunca `PetCD`, `MinionCD` ou `CattleCD` (o `BeamTargetUpdateSystem` tambÃ©m pula pet e minion);
  - vocÃª pode ferir: `FactionCD.CanAttack(jogador â†’ alvo)`, a checagem do ataque do jogador;
  - Ã© hostil: `FactionCD.CanAttack(alvo â†’ jogador)`, a mesma que o `AttackPlayerSystem` faz antes de um monstro te acertar. Animais de fazenda e criaturas neutras falham aqui;
  - nÃ£o estÃ¡ com `ImmuneToDamageCD = Immune`.
- Controle via Rewired: `PlayerInput.rewiredPlayer.controllers.Joysticks` e `IGamepadTemplate`, que dÃ¡ nomes fixos aos botÃµes em qualquer controle.
- Config: um arquivo por opÃ§Ã£o (`API.Config.Register` com `float`, `bool`, `string`), pelo mesmo motivo do Crafting Range.

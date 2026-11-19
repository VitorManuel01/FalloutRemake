# Backlog de Melhorias e Evolução do Gameplay — FalloutRemake

> **Data do Registro:** 16/11/2026  
> **Tipo de Documento:** Planejamento futuro e backlog de requisitos (nenhuma implementação aplicada nesta etapa)  
> **Base de Referência:** Consolidação `main` / `origin/main` após `f38a7f2` e suíte de [PROJECT_STATUS.md](PROJECT_STATUS.md)

---

## 1. Diretriz Arquitetural Central (Desacoplamento Combate × Estado × Apresentação)

> **Princípio obrigatório (itens 2, 3, 5, 17, 18 e 29 — extensível a 8, 25, 26, 27 e 31):**

O cálculo de estado lógico do combate e dos personagens **não deve depender nem ficar bloqueado aguardando o término visual das animações**:

1. **Separação estrita em três camadas:**
   - **Lógica de Combate (`CombatSession` / regras):** calcula imediatamente acertos, dano, efeitos críticos, remoção de HP, retirada de combatente morto/inconsciente/fugitivo da lista ativa e condição de término de combate.
   - **Estado dos Personagens e do Mundo (`WorldSession`):** registra posição autoritativa, armas empunhadas, condições, cadáveres, inventário e tempo de jogo sem aguardar tweens visuais.
   - **Apresentação Visual e Áudio (`Preview`):** consome eventos enfileirados/emitidos pela lógica e reproduz de forma contínua e natural as animações (saque de arma, estocada, reação física, múltiplos tipos de morte, projéteis e sons sincronizados).
2. **Transição *seamless* de saída do combate:** quando o último inimigo recebe dano fatal (ou o combate termina), ele sai imediatamente da lista de combatentes vivos no estado lógico enquanto a sua animação de morte termina de tocar normalmente na cena — sem travadinhas de milissegundos, sem congelar o modo de turno e sem teletransportar ou reproduzir caminhadas fantasmas do jogador após sair do combate.

---

## 2. Agrupamento por Blocos de Trabalho (Visão de Planejamento)

| Bloco | Tema | Itens Incluídos | Foco Principal |
| :--- | :--- | :--- | :--- |
| **Bloco A** | **Combate Desacoplado, Animações & Áudio** | **#2, #3, #5, #17, #18, #25, #26, #29, #31** | Saque animado ao iniciar combate, morte imediata no estado lógico com animação contínua/variada (formigas e humanos), zero caminhada residual pós-combate, variação de ataques, reações físicas (dano/esquiva/bloqueio), fim de combate inteligente, sincronia exata animação↔dano↔som e opções de velocidade (clássico/moderno). |
| **Bloco B** | **Movimentação, Travessia, Sneak & Destaque** | **#1, #13, #14, #15, #22, #33** | Cancelar/redirecionar caminhada e corrida em andamento ao clicar em outro hex, saída natural de Cameron desviando do jogador, troca automática de área ao pisar na saída (sem `Enter`), entrada limpa na 2ª área sem andar de fora do mapa, animação furtiva + ativação pelo Skilldex e destaque diferenciado para objetivos interativos. |
| **Bloco C** | **Lança 3D, Cobertura Visual & IA Tática** | **#8, #21, #27, #28** | Lança 3D em voo no arremesso com colisão por tipo de parede (fincar em metal fino vs. ricochetear/parar em parede grossa), recuperação refletida no inventário, indicador azul de cobertura + animação de agachar/espiar-atirar e IA tática natural sem vantagens artificiais. |
| **Bloco D** | **Mundo Vivo & Reforços em Combate** | **#19** | Avanço proporcional de tempo durante ações/turnos de combate para rotinas de NPCs/criaturas fora da luta, permitindo entrada dinâmica na iniciativa quando perceberem hostilidade. |
| **Bloco E** | **HUD, Interface Clássica, Pip-Boy & Log** | **#6, #7, #10, #11, #12, #20, #23, #24** | Bloqueio do Pip-Boy até entrega em Arroyo, remoção de textos flutuantes sobre contêineres, botões melhores de +/- skill, destaque visual em condições e atributos clicáveis no `CHAR`, barra de iniciativa interativa (retratos, pulso, condições, câmera, previsão de rodada), feedback visual de chance/VATS e log de combate expansível com detalhes de rolagem. |
| **Bloco F** | **Persistência Completa, Áudio & QA/Debug** | **#4, #9, #16, #30, #32** | Correção do áudio estourado/robótico do Cameron, múltiplos slots de save + quick save + nome editável, persistência integral do estado do mundo sem reexecutar eventos concluídos, modo debug/cheat de teste rápido e suíte automatizada de cenários end-to-end. |

---

## 3. Registro Completo dos Requisitos (`#1` a `#33`)

### Bloco A — Combate Desacoplado, Animações, Fim de Turno e Áudio Sincronizado

- **[x] #2 — Animação de sacar arma ao entrar em combate e manter postura armada:**  
  *Implementado e validado em `--bloco-a-test`: saque animado (`Equip_Spear`/`Equip_Spear_L`) e postura armada persistida no modelo, com `Spear_Idle_Fidget(_L)` e ataques reais em [CreatureModels.cs](res://src/Preview/CreatureModels.cs).*
- **[x] #3 — Encerramento imediato do modo de turno na morte do último inimigo + animação de morte:**  
  *Implementado e validado: saída imediata do modo de turno no estado lógico enquanto a animação de morte toca perfeitamente.*
- **[x] #5 — Eliminar caminhada fantasma pós-combate:**  
  *Implementado e validado: snap de posição e rotação preservados na saída do combate sem retrocesso.*
- **[x] #17 — Variar animações de ataque dos inimigos:**  
  *Implementado e validado em `--bloco-a-test`: rotação sem repetição consecutiva para humanos via `Human_FO4_Anims.glb` (`Attack_Unarmed_1/2/3/Power` de `H2H`, `Attack_Spear_1/2/3/Power(_L)` de `Spear_*` + `2HM`, e `Attack_Firearm_1` de `Pistol`), Giant Ant via `GiantAnt_FO4_Anims.glb` (`Attack1..5`: +`Attack6.hkx` e `RangedAttack.hkx`) e Radscorpion via `Radscorpion_FO4_Anims.glb` (`Attack1..5`: +`Attack4.hkx` e `Attack5.hkx`), com eventos `HitFrame`/`weaponFire` carregados de `.animlib.json`.*
- **[x] #18 — Morte natural, sem travamento e com variação contextual (+ Animação de morte no meio do combate & cadáver imóvel):**  
  *Implementado e validado em `--bloco-a-test`: eliminação de engasgos na morte, formigas com 3 poses finais distintas de queda sem repetição consecutiva (`Death_Collapse_Natural`, `Death3_Collapse_Natural` via `Death3.hkx` e `Death4` via `GetUp_Left.hkx` invertido, com espasmo `Death1` opcional), radscorpiões com 3 mortes reais do Fallout 4 (`Death1`, `Death2`, `Death3`) e humanos com 5 mortes do Fallout 4 (`Death1`, `Death2`, `Death3`, `DeathBack01`, `DeathChest01`), além de bloqueio total de rotação/movimento do cadáver.*
- **[x] #25 — Reações físicas aos ataques, esquivas e bloqueios:**  
  *Implementado e validado em `--bloco-a-test`: `CombatPhysicalReactions` dispara clipes esqueléticos reais do Fallout 4 por região/direção e esquivas semântica/esquelética para humanos (`Human_FO4_Anims.glb`), Giant Ant (`GiantAnt_FO4_Anims.glb`: `CriticalHit_Head/Torso/LLeg/RLeg`, `Recoil1/2` -> `Hit_Head_Front`, `Hit_Chest_Front`, `Hit_LeftLeg_Front`, `Hit_RightLeg_Front`, `Hit_Stagger_Back`, `Hit_React`, `Dodge_Back`) e Radscorpion (`Radscorpion_FO4_Anims.glb`: `CriticalHit_LeftClaw/LeftLeg/Stinger`, `StaggerSmall/Medium/Large/Forward`, `Recoil1`, `DodgeBack`, `DodgeLeft` -> `Hit_*` + `Dodge_Left`/`Dodge_Back`), combinados a impulso amortecido proporcional.*
- **[x] #26 — Sistema de sons no jogo e sincronização animação ↔ dano ↔ som:**  
  *Implementado e validado: `CombatSfxResolver` e `GameAudioPlayer` com áudio ACM/WAV disparado em frames exatos de impacto (incluindo Spear '8' -> wa81xxx1 e eventos `HitFrame`/`weaponFire` de `Human_FO4_Anims.animlib.json`).*
- **[x] #29 — Fim de combate inteligente:**  
  *Implementado e validado: detecção de fuga/inconsciência e raio de percepção ativa no encerramento.*
- **[x] #31 — Opções de velocidade e apresentação de combate (Clássico vs. Moderno):**  
  *Implementado e validado: `CombatPresentationSettings` com presets Clássico e Moderno configuráveis.*

### Bloco B — Movimentação, Travessia, Sneak e Interação no Mundo

- **[x] #1 — Redirecionamento imediato de rota em exploração (incluindo corrida):**  
  *Implementado e validado em `--bloco-b-test`: `HexWalker.RedirectTo` recomputa e transiciona suavemente o destino mid-step e mid-run mantendo a corrida.*
- **[x] #13 — Saída natural do Cameron com desvio dinâmico:**  
  *Implementado e validado: `InspectTempleNpcRoute(allowDetour: true)` e `DetourHex` no `TempleNpcDeparture` recalculam a rota contornando o jogador se este bloquear o caminho.*
- **[x] #14 — Transição automática por hexágono de saída (sem tecla `Enter`):**  
  *Implementado e validado: pisar no hex de saída aciona `UseExit()` automaticamente durante exploração.*
- **[x] #15 — Entrada limpa na segunda área do Templo:**  
  *Implementado e validado: snap inicial do rig e yaw com reset de Lag/Last eliminam qualquer caminhada fantasma vinda da origem.*
- **[x] #22 — Finalizar Sneak (animação furtiva + integração no Skilldex):**  
  *Implementado e validado em `--bloco-b-test`: botão `HudSneak` no Skilldex alterna sneak acionando os clipes reais do Fallout 4 `Sneak_Idle` (`MT_Neutral_SneakIdle`) e `Walk_Sneak` (`MT_Neutral_SneakWalkForward`) carregados por instância de `Human_FO4_Anims.glb` (mantendo 21 animações nas cenas compartilhadas).*
- **[x] #33 — Destaque de objectives interativos separado do loot:**  
  *Implementado e validado: camada ciano `_interactionObjectives` no layer `15` para portas, armadilhas percebidas não-ocultas e saídas visíveis com pads, mantendo ouro no loot.*

### Bloco C — Armas Arremessadas 3D, Cobertura Visual e IA Tática

- **[x] #8 — Modelo 3D da lança em trajetória no arremesso:**  
  *Implementado e validado: `SpawnThrownSpearFlight` / `CreateWorldSpearModelInstance` renderizam `fallout_spear_handpainted.glb` em arco parabólico 3D ao longo de `WeaponThrown` (`OriginHex` → `LandingHex`) com rotação de voo e anexação de `Spear3DModel` no item em solo (validado em `BlocoCTests` e `--bloco-c-test`).*
- **[x] #21 — Finalizar cobertura com indicador azul e animações táticas:**  
  *Implementado e validado em `--bloco-c-test`: `BuildTacticalArchitectureCover()` + `RefreshCombatCoverIndicators()` exibem marcadores `Sprite3D` `half_blue_shield` / `full_blue_shield` (limpos sincronamente via `ClearCombatCoverIndicators()` ao fim do combate), com clipes reais do Fallout 4 `Cover_Half_Crouch_Idle` (`1HM_CoverCrouchingIdle`), `Cover_Tall_Wall_Back_Idle` (`1HM_CoverStandingIdle`) e `Cover_Firearm_Lean_Shoot` (`Pistol_CoverStandingFireSingle`) preservando os 21 clipes compartilhados dos `.glb`.*
- **[x] #27 — Física, colisão e recuperação de armas arremessadas:**  
  *Implementado e validado: `ThrownObstacleClassifier` / `ClassifyThrownObstacle` / `EnsureRecoverableLandingHex` diferenciam `CritterHit` (`ground_flat`), `ThinMetalWall` (`embedded_metal`), `ThickStoneWall` (`ricochet_stone_floor`), `Ground` e `SceneryObstacle`, garantindo pouso recuperável com 0% de chance de quebra, recolhimento intacto no chão (`FriendlyGroundInteraction`) e retorno ao inventário (validado em `BlocoCTests` e `--bloco-c-test`).*
- **[x] #28 — IA de combate mais natural:**  
  *Implementado e validado: `CombatAi` (`TryRepositionForBlockedShot`, `TryStepToPreAttackCover`, `TrySeekPostAttackCover`, `TryFlankingRoute`, `BfsReachablePaths`, `CanAttackClearFrom`) contorna `AimBlocked` lateralmente, usa cobertura com AP excedente antes/depois do disparo e flanqueia gargalos ocupados sem trapaças e dentro do teto estrito de AP (`BlocoCTests` — 609 grupos — e `--bloco-c-test`).*

### Bloco D — Mundo Vivo e Entrada Dinâmica em Combate

- **[x] #19 — Mundo vivo durante o combate e entrada contínua de novos inimigos:**  
  O mundo não deve congelar durante o combate: simular passagem proporcional de tempo por ações/turnos para que NPCs e criaturas fora da luta continuem suas rotinas; ao perceberem hostilidade e satisfazerem critérios de entrada, devem ser inseridos dinamicamente na barra de iniciativa do combate ativo.  
  *Concluído na fatia do Templo (runtime: `BlocoDTests`, 3 grupos; cena: `--bloco-d-test` → `BLOCO_D_OK`):* `CombatSession.WorldElapsed` entrega ao mundo a fração proporcional dos 5 s da rodada a cada turno (`ElapseWorldShare`; soma exata de `CombatRoundTicks` por rodada, relógio da luta inalterado); `WorldSession.LiveWorldRandom` liga a opção (nula = comportamento original, em que `zclrat`/`zclscorp` não andam com `combat_is_initialized`; a prévia a liga fora dos testes roteirizados); os errantes de fora andam por `Wander` sem invadir hexes dos combatentes, a navegação fixa da luta passa a vê-los na nova posição (`CombatBystanders`) e quem passa a perceber a luta entra pela regra do #29 (`TryJoinNearbyEncounterCritters`), ordenado na iniciativa da rodada seguinte. `WorldTimeElapsed` traz os hexes percorridos (`Paths`) e a prévia anima a caminhada hex a hex sem segurar a luta (`CombatViewAdapter.WalkWanderers`); a barra de iniciativa do bloco E (`CombatInitiativeBar`, recalculada de `CombatSession.Combatants`) lista quem entra na próxima rodada (verificado em `--bloco-d-test` com uma entrada encenada por `TryJoinCombatant`). *Limites:* as rotinas vivas cobertas são as dos errantes do Templo (os únicos com eventos temporizados no mapa); scripts de NPC com rotinas próprias ficam para quando houver mapas com eles; a entrada em combate é provada no runtime (no roteiro da cena, `joiners=0`).

### Bloco E — HUD, Interface Clássica, Ficha CHAR, Pip-Boy, Log e VATS

- **[x] #6 — Bloqueio de progressão do Pip-Boy até o prólogo de Arroyo:**  
  Manter o Pip-Boy indisponível no início do jogo até o momento narrativo/de progressão em que o Chosen One o recebe após vencer/passar pelo Cameron e sair para Arroyo (`WorldRest.HasPipBoy`, `ModularHud25D.SetPipBoyAvailable`, `ModularHudActions.OpenHudPip`; override preservado via `PipBoyFromStart`).
- **[x] #7 — Remover texto flutuante acima dos contêineres:**  
  Retirar os rótulos de texto flutuantes acima dos contêineres no cenário (`ContainerCaption` oculto e fora de `_worldLabels` em `SceneEntityVisuals`), mantendo a identificação limpa pelo inspetor/interação/cursor.
- **[x] #10 — Botões melhores para aumentar/diminuir skills:**  
  Aprimorar usabilidade, área de clique e resposta visual dos controles `+` / `-` de alocação de pontos de perícia (`SkillSheetClassicLayout` / `SkillSheetWindow`: hitboxes amplas por linha, steppers dedicados `SheetSkillMinusCurrent`/`SheetSkillPlusCurrent`, sem captura de seleção por hover).
- **[x] #11 — Destaque visual nas condições clicadas no menu CHAR:**  
  Ao clicar em uma condição na ficha `CHAR` e na criação de personagem, realçar a cor da tipografia (`SelectCondition`, `SheetHighlight`, `ApplyCreationInfoHighlight`) para feedback claro de seleção ativa.
- **[x] #12 — Destaque visual nos atributos clicados no menu CHAR:**  
  Ao clicar em atributos secundários na ficha `CHAR` (*Armor Class*, *Action Points*, *Carry Weight*, etc.) e na criação, alterar a cor do texto via clique (`SelectDerived`, `CreationClickHit`) para indicar o item selecionado.
- **[x] #20 — HUD de barra de iniciativa completa:**  
  Implementar barra/faixa de iniciativa (`CombatInitiativeBar` integrada ao `PreviewHud`/`CombatViewAdapter`) com:
  - retratos/ícones dos combatentes na ordem de turno (`Portrait`);
  - contorno pulsante no combatente ativo;
  - ícones de condições (`VEN`, `CEG`, `ALE`, `CAI`);
  - clique no retrato para centralizar a câmera no respectivo combatente;
  - previsão visual da próxima rodada (`NextRoundChangedBadge`) quando houver mudança de ordem ou entrada de novos participantes.
- **[x] #23 — Feedback visual da chance de acerto / VATS:**  
  Aprimorar a leitura visual em cena/mira para chance de acerto e seleção de partes do corpo (`ReticleHitBadge` em `CombatTargetPresentation`, `VatsBodyDiagram` e `CalledShotBreakdown` com fórmula, `DT`/`DR` e dica de crítico em `CalledShotWindow`).
- **[x] #24 — Log de combate expandido:**  
  Manter por padrão as mensagens curtas clássicas no visor CRT/log e oferecer expansão opcional (`HudLogExpandToggle` `[+] LOG`/`[-] LOG` e `HudExpandedLogPanel` com detalhamento de rolagens, dano bruto/final, `DT`/`DR`, críticos e motivos de erro).  
  *Verificado por `--bloco-e-test` (`BLOCO_E_OK`), suítes de regressão e `Validate-Temple.ps1` (`26/26` etapas).*

### Bloco F — Áudio de Cameron, Persistência Completa, Debug/Cheat e Testes E2E

- **[x] #4 — Corrigir áudio do Cameron (distorcido/robótico):**  
  Investigar e corrigir a decodificação/taxa/formato do áudio de voz do Cameron (ACM / reprodução no Godot), eliminando o som estourado e robotizado.
  *Corrigido e validado:* `AcmDecoder.SubbandSynthesis` agora segue o `juggle_block` do libacm (todas as colunas intercaladas por nível, wrap de `2*cols-2`, viés `+1` da primeira passada, linhas em blocos de `(2048>>level)-2`); o fator de amplitude do bloco é lido sem sinal. Evidência: `TempleInspector --acm-report` decodifica e grava WAVs; os SFX `icombat1/wa81xxx1/ammo` batem 100% amostra a amostra com o decodificador `interplayacm` do ffmpeg (o antigo divergia em média 68–309 por amostra) e os blocos iniciais do CAM1/CAM2/CAM7 também (o ffmpeg falha adiante nessas falas). `--talking-head-test` compara o SHA-256 das 6144 primeiras amostras do CAM1 com a saída do ffmpeg. Os SFX declaram 1 canal (sem problema de taxa).
- **[x] #9 — Múltiplos save slots, Quick Save e nome editável no save manual:**  
  Substituir o slot único por múltiplos slots de salvamento, atalho de *Quick Save* e campo pré-preenchido com edição de nome antes de confirmar o save manual.
  *Implementado e validado:* `CheckpointSlots` (runtime) com slot de quick save (o caminho histórico do checkpoint único) + 10 slots manuais, cada um com `.meta.json` (nome, data, mapa, personagem, XP) sem alterar o contrato v14. Janela SAVE/LOAD com lista de slots, campo de nome pré-preenchido e editável; K/F6 quick save, R/F7 quick load, F4/F5 abrem as janelas. Testes: `BlocoFTests` (#9) e `--bloco-f-test` (`SAVE_SLOTS_OK`).
- **[x] #30 — Persistência completa do estado do mundo:**  
  Complementando o `#9`: garantir que os save-slots persistam integralmente posições, inventários, equipamentos, estados de NPCs, cadáveres, portas, explosivos/armadilhas, scripts e progresso do mapa, retomando sem recriar eventos ou ações já concluídas.
  *Lacuna encontrada e fechada:* a fila de eventos dos errantes (`WanderTimers`) não era salva, então carregar um save sorteava os primeiros passos de novo (o teste antigo afirmava isso e foi atualizado). Agora vai no checkpoint como campo opcional `Wander` (omitido quando vazio; saves v14 antigos continuam válidos) e é validado na restauração. `BlocoFTests` #30 compara uma impressão digital do estado vivo (posições, portas, inventários, carregados, derrotados, sobreviventes, relógio, HP, veneno, eventos) antes e depois de restaurar e depois de 4 avanços de tempo com os mesmos dados. *Limite:* cobre o que essa impressão lista; estados ainda não modelados no runtime ficam fora.
- **[x] #16 — Modo Debug / Cheat para agilizar testes:**  
  Adicionar painel/comandos explícitos de desenvolvimento isolados do gameplay normal (ex.: *one-hit kill*, *god mode*, matar todos os hostis da área, conceder itens no inventário e atalhos correlatos) para acelerar testes manuais.
  *Implementado e validado:* `CombatCheats` (modo deus via `CombatantState.Invulnerable`, golpe fatal), `CombatSession.CheatKillHostiles` e, fora de combate, `WorldSession.DebugKillHostilesOnMap` (derrota + XP registrados como luta vencida) e `DebugGrantItem` (tira o item de um contêiner do mapa pelas mesmas regras de origem e peso). Painel só com `--debug-cheats` (F10); nunca é salvo. Testes: `BlocoFTests` (#16, 2 grupos) e `--bloco-f-test` (`DEBUG_CHEATS_OK`).
- **[x] #32 — Suíte automatizada de cenários end-to-end:**  
  Construir testes reproduzíveis (com relatório detalhado de falhas) cobrindo cenários integrados completos: combater formigas, derrotar Cameron, bloquear a passagem de saída do Cameron, atravessar áreas, salvar/carregar múltiplos slots e arremessar armas com colisão/recuperação.
  *Implementado:* `--e2e-test` roda 7 cenários (formigas, duelo com o Cameron, bloqueio da saída do Cameron + travessia, áreas do Templo, múltiplos slots, arremesso com colisão/recuperação, arremesso 3D/ricochete), cada um restaurando o estado inicial, e grava `.local/e2e/e2e-report-*.json` com mensagem e pilha de cada falha. *Limite:* os cenários reutilizam as verificações existentes como passos; o do duelo põe o jogador no nível 2 pelo destino da escada (como o teste do talking head) antes de seguir a pé.
- **[x] Revisão de áudio com sons do Fallout 4 (pedido do bloco F):**  
  *Implementado e validado:* 29 sons curados da instalação local do Fallout 4 em `Assets/Audio/FO4/` (`fo4_sfx_manifest.json` com arquivo de origem e SHA-256; `.xwm` convertidos com o `xwmaencode.exe` oficial): lâmina média (golpe/impacto), saque/guarda corpo a corpo, radscorpion (`Fallout4 - Sounds.ba2`) e formiga (o FO4 base não tem formigas; vêm do arquivo de port `Fallout34_2 - Main.ba2` instalado). `Fo4CombatSounds` escolhe pela intenção do evento (golpe, impacto, ferimento, morte, saque, guarda, voo); armas de fogo, interface e vozes humanas seguem clássicas. Opção "Sons de combate do Fallout 4" em PREFERENCES (ligada no jogo, desligada nos testes roteirizados). `--bloco-f-test`: `FO4_COMBAT_SOUNDS_OK` numa luta real.
- **[x] Teste de troca das animações de lança (Wasteland Spears 1.02):**  
  *Implementado como opção de teste:* o mod só traz ataques 1HMSpear (sem sacar/guardar/parado/andar). Os HKX de terceira pessoa foram extraídos do BA2 para `.local/wasteland_spears`, importados e espelhados pelo pipeline de animação e exportados por `tools/Export-WastelandSpearAnims.py` para `Assets/Characters/WastelandSpear_FO4_Anims.glb` (+ `.animlib.json`, mesmo esqueleto do `Human_FO4_Anims`). A opção "Ataques de lança: Wasteland Spears (teste)" (ou `--wasteland-spears`) troca só `Attack_Spear_1/2/3/Power(_L)`; sacar, guardar, parado e andar continuam os do jogo. `--bloco-f-test`: `WASTELAND_SPEARS_OK`. *Não verificado:* aparência visual dos golpes de uma mão com a pegada de duas mãos do jogo.

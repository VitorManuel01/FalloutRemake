# PRL-01 + PRL-02 — Auditoria `.int` de Arroyo e primeira fatia jogável

> **Data:** 19/11/2026 · **Worktree:** `D:/Dev/FalloutRemakeClaude` (`agent/claude-work`, base `e6ea06c`)
> **Dados:** instalação vanilla `Fallout 2 English` (`arvillag.map` `0EDCDFF2…`). O perfil RPU **não** foi auditado para as quests.
> **Roteiro:** [prologo-arroyo-roadmap.md](prologo-arroyo-roadmap.md)

## 1. Ferramentas de auditoria (fato verificado)

| Comando `TempleInspector --data-dir <dados> …` | O que prova |
| :--- | :--- |
| `--prologue-script-report` ([ArroyoPrologueScriptAudit.cs](../../tools/TempleInspector/ArroyoPrologueScriptAudit.cs)) | Para os mapas 3, 126, 4, 35 e 5: ExitGrids agrupados, objetos com script, e para cada `.int` os procedimentos, GVAR/MVAR/LVAR lidos e escritos, argumentos literais dos opcodes de quest (XP, perícias, itens, saídas) e falas resolvidas do `.msg`. Estático, sem execução. |
| `--prologue-travel-report` ([PrologueTravelReport.cs](../../tools/TempleInspector/PrologueTravelReport.cs)) | Uma `WorldSession` viva atravessa todas as saídas reais `4→35→4→5→(Mapa-Múndi)→4→126→3→126→4`, conserta o poço, treina com Jordan e sobrevive a save/load. |

Os nomes de opcodes seguem o registro do `interpreter_extra` do fallout2-ce (**inferência técnica**); a ordem dos operandos foi conferida contra spans já homologados (`ArroyoElderAudit`, `ArroyoRewardProfile`).

## 2. Grafo de saídas do prólogo (fato verificado nos `.map`)

| Origem | Hexes | Destino (mapa/elev/hex) |
| :--- | ---: | :--- |
| `arcaves` (3) elev 0 | 24 | `artemple` 126/0/16486 |
| `arcaves` (3) elev 2 | 3 | `arvillag` 4/0/20517 (saída do Templo) |
| `artemple` (126) | 3 · 15 | `arcaves` 3/0/28707 · `arvillag` 4/0/11683 |
| `arvillag` (4) | 3 · 25 · 21 · 39 | `arcaves` 3/2/14128 · `artemple` 126/0/21503 · `argarden` 35/0/21068 · `arbridge` 5/0/16886 |
| `argarden` (35) | 20 | `arvillag` 4/0/12104 |
| `arbridge` (5) | 30 · 31 | `arvillag` 4/0/28905 · **Mapa-Múndi** (`destinationMap = -2`, tile `-1`) |

## 3. O que já roda na sessão (fato verificado: código + testes)

- **Travessia multi-mapa:** `ArroyoPrologue.Maps = {3,126,4,35,5}` ([ArroyoQuests.cs](../../src/Runtime/ArroyoQuests.cs)) é o perfil de áreas da sessão viva e do carregamento ([TemplePreview.cs](../../src/Preview/TemplePreview.cs), [CheckpointPreview.cs](../../src/Preview/CheckpointPreview.cs)). A travessia já era genérica por ExitGrid (`WorldSession.UseExit`); a recompensa de entrada continua concedida uma única vez.
- **Saída para o Mapa-Múndi:** `ExitStatus.WorldMap` ([TempleTravel.cs](../../src/Runtime/TempleTravel.cs)) — reportada, nunca percorrida (a viagem é `PRL-05`).
- **Poço (`aswell.int`, `use_skill_on_p_proc` @2326):** `action_being_used == SKILL_REPAIR (13)` e `LVAR 0 == 0` → `give_exp_points(100)`, `MVAR 4 = 1`, `LVAR 0 = 1`. **Sem rolagem.** `WorldSession.UseSkillOn` exige estar adjacente.
- **Jordan (`acjordan.int`):** guarda em `talk_p_proc` @7226 — recusa (`Node001`, fala 102) se `IN < 4`, `LVAR 7 == 1` ou `Melee < 36`; senão `Node002` (103: "Sure"/"No, thanks"). `Node003` @9514: `game_time_advance(8h)`, `critter_mod_skill(dude, MELEE, 10)`, `LVAR 7 = 1`. Os pontos entram como `PlayerCharacter.ScriptSkillPoints` (CE `skillAddForce`; metade numa perícia marcada, que os dobra — **inferência** do CE).
- **Persistência:** `SavedArroyoQuests` opcional dentro do v14 (`WorldCheckpoint.Quests`), vinculado à impressão digital do perfil; XP recalculado a partir do estado, nunca duplicado.
- **Perfil verificado por hash e spans:** `ArroyoQuestProfile.Create` recusa qualquer `.int`/`.map` diferente; sem ele, poço e Jordan ficam `UnverifiedSource`.
- **Preview:** Skilldex → **Reparos** habilitado com cursor de alvo (aproxima e aplica no poço); diálogo de Jordan na nova [ClassicDialogueWindow.cs](../../src/Preview/ClassicDialogueWindow.cs) (semente do motor genérico).

**Testes:** 7 grupos novos em [PrologueTests.cs](../../tools/TempleInspector/PrologueTests.cs) (626 no total); `--prologue-test` headless (`PROLOGUE_PREVIEW_OK`) incluído em `Validate-Temple.ps1`.

## 3b. Motor de diálogo por INT (segunda fatia)

- **[IntDialogueMachine.cs](../../src/Runtime/IntDialogueMachine.cs):** interpretador **limitado** do INT original — pilha de dados, pilha de retorno e `push_base`/`pop_to_base` com a semântica do fallout2-ce; só opcodes em lista branca (aritmética, desvios, variáveis, `gsay_*`/`giq_option`, perícias, itens de inventário, XP, tempo). Qualquer outro opcode encerra como `Unsupported` com o offset, e **nada** é aplicado. Suspende onde o CE espera o jogador (`gsay_end`, `gsay_message`). As globais do script são reinicializadas a cada conversa a partir do cabeçalho (**inferência**: o CE não as salva).
- **[WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs):** hospedeiro com efeitos encenados e commit atômico ao fim da conversa; Esc no meio descarta tudo. Persistência em `WorldCheckpoint.Script` (`SavedScriptWorld`, opcional dentro do v14): GVAR/MVAR/LVAR escritos, itens concedidos ou tomados (reaplicados no load, nunca reexecutados), XP e pontos de perícia derivados, áreas conhecidas.
- **Perfil:** `ScriptDialogueProfile` aceita só `acmorlis`, `acnagor` e `acmynoc` com os hashes vanilla auditados; LVARs de um mapa nunca visitado nascem zerados no tamanho declarado no `scripts.lst` (como o CE); lista de mensagens N = linha N−1 do `scripts.lst`.
- **Itens de script:** o NPC entrega um item do **próprio inventário do MAP** (Morlis → Flint) ou cria um item (`create_object_sid` → Sharpened Spear, PID 280); o jogador entrega itens carregados (lança, pederneira). Extensão do livro de itens em [ItemGrants.cs](../../src/Runtime/ItemGrants.cs) (`GrantScriptItem`, `TakeForScript`), sem alterar as linhas `Consumed`/`Taken` já homologadas.
- **Cadeia verificada nos dados reais** (`--prologue-dialogue-report`, `PROLOGUE_DIALOGUE_CHAIN_OK`): Mynoc pede a pederneira se o jogador carrega uma lança e tem Percepção > 5 (`GVAR_ARROYO_SPEAR = 2`) → Morlis (Diálogo > 50 abre a opção; `roll_vs_skill`) entrega o Flint e **50 XP** → Mynoc consome lança + pederneira e entrega a Sharpened Spear (`GVAR 183 = 3`) → Nagor entrega a missão do Smoke (`GVAR_ARROYO_DOG = 1`); save/load byte a byte idêntico.
- **Preview:** Morlis, Nagor e Mynoc conversam pela `ClassicDialogueWindow`; `--prologue-test` também valida Nagor (`PROLOGUE_DIALOGUE_OK`) e o abandono com Esc.
- **Testes:** 3 grupos em [ScriptDialogueTests.cs](../../tools/TempleInspector/ScriptDialogueTests.cs) com um programa INT montado à mão (629 no total).

## 3c. Resgate do Smoke (terceira fatia)

- **[WorldSmoke.cs](../../src/Runtime/WorldSmoke.cs)** reproduz três spans verificados de `acdog.int` (hash `E9837926…`): `map_enter_p_proc` mostra o cão só com `GVAR 191 != 0`; `critter_p_proc` em argarden, a menos de 6 hexes e com `LVAR 0 == 0`, faz `LVAR 0 = 1`, `party_add`, fala 14:905 ("Woof! Woof!") e `GVAR 191 = 2`; em qualquer outro mapa um cão que segue o jogador sai do grupo (`LVAR 0 = 2`). O estado fica nas variáveis do próprio script (`SavedScriptWorld`), sem campo novo no save.
- **Nagor `Node009`** (pelo interpretador): com `GVAR 191 == 2` → `GVAR 191 = 5`, karma +5 e **100 XP** uma única vez (`LVAR 7`). Não exige o cão por perto (fato do bytecode).
- **Cadeia real** (`--prologue-dialogue-report`): Nagor → argarden (cão junta-se) → vila (cão volta) → Nagor paga 100 XP; XP total de diálogos 150; save/load idêntico.
- **Preview:** o cão aparece em argarden depois da missão e some ao se juntar; o passo do jogador dispara a verificação; o Pip-Boy lista as missões da vila (Smoke, lança, poço, Jordan) e lê karma/reputação pela camada de script. `--prologue-test` valida tudo (`PROLOGUE_SMOKE_OK`).
- **Inferências / limites:** seguindo o jogador em argarden e em casa na vila, em volta de `Nagor_Tile`, o cão é desenhado (`PRL-04`, seção 3m). A troca de time (`critter_add_trait` team 0/1) não é modelada, porque não há combate com aldeões. A morte do cão (`destroy_p_proc`, `GVAR 191 = 4`) exige combate em argarden, que ainda não existe.

## 3d. Hakunin e Lucas (quarta fatia)

- **Perfil:** `ahhakun.int` (`36A9FB79…`) e `acfist.int` (`29CA40A6…`) entram no `ScriptDialogueProfile`; os dois conversam pela `ClassicDialogueWindow`.
- **Novos opcodes no subconjunto** (só no jogador): `get_poison`, `poison` com valor negativo (cura, `critterAdjustPoison` sem resistência — uma dose continua `Unsupported`), `critter_heal` (até o máximo) e `get_critter_stat(dude, 8)` = PA máximos. É o que os nós de cura de Hakunin (`Node993/014/015/026`: HP cheio e veneno zerado) e a triagem de Lucas (`Node004a`) usam.
- **Hakunin:** a conversa real dá a missão das plantas (`GVAR_KILL_EVIL_PLANTS = 4`, opção "Did you just ask me to weed your garden?" e variantes); a conversa seguinte reconhece a missão ativa. **A conclusão depende de matar as Spore Plants** (`acsporpl destroy_p_proc` → `GVAR 9 = 7` e 100 XP só na última), e o combate fora do Templo ainda não existe; a recompensa (`Node018`: `GVAR_KNOWLEDGE_HEALING_POWDER = 2` e 2 Healing Powder criados) está no bytecode, mas não é alcançável no jogo ainda.
- **Lucas** (o script de desarmado é dele, não de Feargus): `Node011/012` faz `critter_mod_skill(dude, UNARMED, 40 − atual)` / `(55 − atual)` e passa 24 h — eleva Desarmado até 40 ou 55, conforme a triagem por AG/PA/Desarmado do `Node004a`. Fato verificado: na ficha do relatório (Desarmado 54) o treino deu exatamente 1 ponto (→ 55). A conversa seguinte só flutua "I have taught you all I can".
- **Cadeia real** estendida (`PROLOGUE_DIALOGUE_CHAIN_OK`): exige também `GVAR 9 = 4` e Desarmado ≥ 55. **Headless:** `PROLOGUE_VILLAGERS_OK`. **Testes:** 631 grupos (novo: cura/veneno/PA e recusa de dose).

## 3e. Combate contra as Spore Plants e recompensa de Hakunin (quinta fatia)

- **Auditoria** (`--spore-plant-report`): PRO `00000016.pro` (`BC969666…`) — 40 HP, 7 PA, 85 XP, pacote de IA 5 "Spore Plant", flags `0x61E0` (inclui `CRITTER_LONG_LIMBS` 0x2000). A arte `maplnt*.frm` **não tem animação de andar** (`…ab.frm` ausente). Formiga e radscorpion **não** têm Long Limbs (flags 96 e 64).
- **Combate** ([WorldCombat.cs](../../src/Runtime/WorldCombat.cs), [CombatantState.cs](../../src/Runtime/Combat/CombatantState.cs)): a planta entra em `EncounterPids` com o pacote 5; a arma natural de qualquer criatura com Long Limbs alcança 2 hexes (CE `weaponGetRange`; o comentário já previa, o código usava 1). `CombatantState.Immobile` — criatura cuja arte não anda — nunca recebe caminho nem executa `Move` (**inferência**: no CE o registro da animação de andar falha). Uma criatura imóvel só abre o encontro com o jogador dentro do alcance dela, pela mesma regra do projeto de não abrir lutas que nunca terminariam.
- **`acsporpl destroy_p_proc`** ([WorldSporePlants.cs](../../src/Runtime/WorldSporePlants.cs), hash `4771F607…`, spans @2702/@3344): cada morte (combate, explosão ou o "matar hostis" de debug) faz `MVAR 1 += 1`; na segunda (`MVAR 1 == 2`, literal do bytecode) exibe 18:150 ("You have rid the garden of all the plants of dark soul."), `GVAR 9 = 7`, karma + 0 e **100 XP**. O load recusa um contador que não bata com as plantas mortas.
- **Hakunin** (`GVAR 9 == 7`): o motor de diálogo entrega **2 Healing Powder** criados e `GVAR_KNOWLEDGE_HEALING_POWDER = 2`; depois ele passa a oferecer cura e preparo de pó. Para isso `add_mult_objs_to_inven` de um objeto recém-criado vira uma pilha da quantidade pedida (CE `itemAdd`).
- **Mão:** itens criados por script (a Sharpened Spear, PID 280) passaram a ser empunháveis — a mão consulta o PRO da concessão quando o mapa não o lista.
- **Cadeia real** (`PROLOGUE_DIALOGUE_CHAIN_OK`): com a lança afiada, as duas plantas morrem sem se mover (85 + 85 + 100 XP) e Hakunin paga. **Headless** (`PROLOGUE_PLANTS_OK`): aproximar abre a luta real (a planta percebe a 2 hexes), o fim passa pelo `FinishCombat` do Preview. **Testes:** 634 grupos.
- **Limite:** a apresentação 3D da planta em combate usa o que o Preview já tem para criaturas sem modelo dedicado (ator de `PRL-04`).

## 3f. Skilldex Ciência e Furtar (sexta fatia)

- **Regras (fallout2-ce, código público consultado):** `skillUse` — Ciência sem script = mensagem 552 de `skill.msg`, sem rolagem; Furtar abre `inventoryOpenStealing`. `skillsPerformStealing`: modificador `1 − cliques`; sem o perk Pickpocket, `−4 × tamanho` do item e `−25` se o alvo está de frente (`_is_hit_from_front`, já em `SneakRules.HitFromFront`); chance = modificador + Furtar, teto 95; rolagem do ladrão com a chance de crítico dele; crítico → nunca flagrado, falha crítica → flagrado, senão rolagem de flagrante com o Furtar do alvo − modificador. XP ao fechar sem flagrante: 10 + 20 + 30… com teto `300 − Furtar`. Flagrado: a janela fecha e roda o `pickup_p_proc` do alvo. As armas na mão e a armadura do alvo não aparecem.
- **Ordem do CE:** o `use_skill_on_p_proc` do alvo roda primeiro pelo interpretador (novos opcodes `action_being_used`, `script_overrides`, `source_obj`); com `script_overrides` o padrão é pulado — Ciência nas plantas/brâmanes rola e mostra a fala do script; Furtar em plantas, brâmanes, formigas e escorpiões é recusado. `acvillgr` rola Furtar e tira 3 de karma no sucesso, sem bloquear. Só então `CRITTER_NO_STEAL` (mensagem 50 de `inventry.msg`).
- **Escopo verificado:** scripts de perícia por hash (`acvillgr`, `acwarior`, `aceric`, `acjordan`, `acbrahmn`, `acsporpl`, `aswell`, mais os de diálogo). O inventário da Anciã fica fora (é da missão dela). Colocar itens no alvo (*planting*) não está no subconjunto. Itens furtados entram no ledger de concessões (save/load sem reexecutar).
- **Preview:** botões **Ciência** e **Furtar** ativos com cursor de alvo e aproximação; o furto usa uma janela simples (lista do inventário do alvo + "[Encerrar]"), não a tela de saque clássica. **Real:** `--prologue-dialogue-report "Science@acsporpl;Steal@acfist;…"`. **Headless:** `PROLOGUE_SKILLS_OK`. **Testes:** 637.

## 3g. Ervas de argarden e troca de pós com Morlis (sétima fatia)

- **[WorldArgarden.cs](../../src/Runtime/WorldArgarden.cs)** (hash `078C6840…`, spans @3402/@3574/@7126/@7516): na 1ª entrada e após 24 h de jogo, `Make_Plants` cria 2–4 Broc Flower (272) e 2–4 Xander Root (271) em `tile_num_in_dir(MVAR 5, random(0,5), random(0,10))`, com MVAR 5 ciclando 18682 → 23323 → 28695; mantém uma Broc no hex 24298. Ficam no chão como itens de script (uma pilha por PID; salvas como concessões). Geckos (`Make_Geckos`) e luz ficam fora.
- **Real** (`--prologue-dialogue-report trade`, `PROLOGUE_HERB_CHAIN_OK`): ervas recolhidas → Hakunin `Node023` prepara `min(Broc, Xander)` pós → Morlis `Node007` troca 3 Healing Powder por uma pederneira criada; save/load idêntico.
- **Testes:** 2 grupos em [ArgardenHerbTests.cs](../../tools/TempleInspector/ArgardenHerbTests.cs) (1ª entrada, guarda do 24298, nada antes de 24 h, renascimento depois, recolha e save/load; 639 no total). **Headless:** `PROLOGUE_HERBS_OK` — as ervas aparecem no chão de argarden e são recolhidas pelo caminho normal do Preview.
- **Correção:** o Preview nomeava objetos só pelos PRO do mapa e quebrava ao desenhar itens criados por script (ervas; PIDs 271/272 não são dependências de argarden); agora usa o PRO da concessão.

## 3h. Plantio, hostilidade após o flagrante e geckos de argarden (oitava fatia)

- **Plantio ([WorldSkillScripts.cs](../../src/Runtime/WorldSkillScripts.cs), `PlantItems`/`PlantItem`):** segue `_move_inventory(isPlanting)` + `skillsPerformStealing` + `itemAttemptAdd` do fallout2-ce. A rolagem vem antes de tudo (572 flagrado / 573 plantado, de `skill.msg`). Depois um não bípede sem `CRITTER_BARTER` não tem espaço, e o peso do alvo não pode passar do `STAT_CARRY_WEIGHT` dele (mensagem 26 de `inventry.msg`). O item plantado vira uma linha de depósito com o crítico como destino. Ele pode ser furtado de volta e é salvo: a restauração aceita esse destino. O que foi tirado do próprio alvo nessa janela volta ao inventário dele. Os itens equipados ficam fora da lista. Correção no furto, para seguir a CE: o peso que o jogador carrega é conferido depois da rolagem (mensagem 25) e não antes.
- **Hostilidade ([WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)):** a regra de cada NPC sai do bytecode verificado (`ArroyoHostilityProfile.Verify`). Guerreiros, Lucas, Eric, Morlis, Nagor, Mynoc e Jordan seguem `critter_p_proc`: com `LVAR 5 == 2` (que o `pickup_p_proc` grava no flagrante) e vendo o jogador, fazem `LVAR 5 = 1` e atacam. Todos atacam com `GVAR 7 == 1`. O `acvillgr` foge com `LVAR 5 == 2` ou `LVAR 6 == 1` (seção 3i; a leitura de que ele não ataca nesse caso foi corrigida lá). Hakunin não ataca no mapa 127. Time e pacote de IA vêm do `map_enter_p_proc` (`critter_add_trait`: trait 6 = time, trait 5 = pacote): todos no time 1, com pacotes guerreiros 1, aldeões 2, Eric 25, Hakunin 4 (corrigido em 29/11/2026; antes o time e o pacote estavam trocados). Na luta entram também os outros críticos verificados, como passivos (`CombatantState.Passive`): não acordam pela visão, não reagem como espectadores e só agem depois de atingidos ou quando o script os torna hostis. Cada golpe do jogador roda o `damage_p_proc` do alvo (`LVAR 6 = 1`, `GVAR 7 = 1`), e então a aldeia inteira entra. Cada morte roda o `destroy_p_proc` (contadores e carma). Para isso o interpretador ganhou `metarule 51` (`critter_kill_type`).
- **Geckos ([WorldArgardenGeckos.cs](../../src/Runtime/WorldArgardenGeckos.cs)):** `argarden.int` e `acgecko.int` estão verificados (hash `1373D3C7…`, SID 200 = linha 200 de `scripts.lst`). Na 1ª entrada e a cada 24 h, `Make_Geckos` roda antes de `Make_Plants`: abaixo de 4 Little Geckos (MVAR 1) cria `random(4,7)` deles, abaixo de 7 cria `random(0,3)`; abaixo de 1 Tough Lil Gecko (MVAR 2) cria `random(1,1)`, abaixo de 3 cria `random(0,2)`. A posição vem do mesmo ciclo do MVAR 5. Para um hex ocupado vale `_obj_attempt_placement` da CE, cujo laço sempre vai até a distância 6. O ACGecko usa pacote 49 e time 39. O Tough Lil Gecko ataca ao ver o jogador; o Little só ataca depois de ferido (LVAR 0, guardado como `Provoked`). A morte baixa o MVAR 1 ou 2. Os geckos entram no MAP da área como objetos criados e são salvos em `SavedScriptWorld.Critters` (opcional); a restauração confere chaves, PIDs e contadores contra os vivos. Fora do subconjunto: a pele com o perk Gecko Skinning (73), o passeio aleatório e as falas de `combat_p_proc`.
- **Relatório real:** `--arroyo-hostility-report` → `ARROYO_HOSTILITY_OK`. Confere as regras das 12 fontes, um plantio com recuperação na mesma janela (+30 XP) e o jogador flagrado ao plantar num guerreiro (`LVAR 5`: 2 → 1). Na luta, 12 passivos ficaram hostis com `GVAR 7`, e o carma caiu de 0 para −40. Em argarden foram criados 4 Little e 1 Tough Lil Gecko; morto o Tough, o MVAR 2 ficou em 0. Um item ficou plantado num aldeão vivo, e o save restaurou tudo igual. As cadeias `PROLOGUE_DIALOGUE_CHAIN_OK` e `PROLOGUE_HERB_CHAIN_OK` continuam passando. Na de ervas, a semente 3 agora rende 2 pós, porque os sorteios dos geckos vêm antes, como no script; a verificação passou a pedir ao menos 1.
- **Testes:** 5 grupos em [ArroyoHostilityTests.cs](../../tools/TempleInspector/ArroyoHostilityTests.cs), com 644 no total. **Headless:** `PROLOGUE_SKILLS_OK` agora também exige opções "Plantar" na janela de furto. Depois de um flagrante, o Preview volta a procurar encontro sem precisar de passo.

## 3i. Fuga dos aldeões, recusa ao Nagor (`Kill_Brat`), pele de gecko e explosivos (nona fatia)

- **Fuga ([WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs), `UpdateVillageFlight`):** o span de fuga do `critter_p_proc` do `acvillgr` (@3804–4078) passou a fazer parte da verificação. Quando o aldeão flagrou o jogador (`LVAR 5 == 2`) ou foi ferido por ele (`LVAR 6 == 1`) e o vê, faz `LVAR 5 = 1` e corre `random(3,10)` hexes. A direção inicial é `rotation_to_tile(jogador → aldeão)`. Se não houver caminho, ele tenta a direção seguinte: no CE, `anim_busy` continua 0 quando não há rota, e o laço dá no máximo 6 voltas. O ponto final fica salvo como sobrevivente (`SurvivingCritter`). A corrida é desenhada pelo caminho do CE (`PRL-04`, seção 3m). **Correção:** o bloco de fuga não tem `else`, então o ramo `GVAR 7 == 1` roda logo depois dele. Com a aldeia hostil, o `acvillgr` também ataca (`ScriptHostile`). O Preview chama a fuga a cada hex andado e logo depois de um flagrante.
- **Recusa ao Nagor ([WorldArroyoBrat.cs](../../src/Runtime/WorldArroyoBrat.cs), `ArroyoBratProfile`):** `Node002a` / `Node007a` gravam `GVAR_ARROYO_DOG (191) = 3`. Com esse valor, o `critter_p_proc` do `acnagor` (@4136) leva Nagor correndo até o hex 9114. Lá, `set_obj_visibility(self, 1)` e `move_to(5000, 2)` o tiram da vila. Aqui ele sai assim que existe caminho até 9114, e a corrida é desenhada até lá (`PRL-04`, seção 3m).
- **`Kill_Brat`:** roda no `map_enter_p_proc` de argarden, depois das ervas (@3792), quando `GVAR 191 == 3` e `MVAR 6 == 0`. Primeiro grava `MVAR 6 = 1`.
  - `kill_critter_type(Dog, 0)` destrói os cães visíveis e vivos. No CE, `objectDestroy` passa por `_obj_remove` e roda o `destroy_p_proc` (`object.cc`): o `acdog` grava `GVAR 191 = 4` e, no mapa 35, `MVAR 7 = 1`.
  - Depois cria, sem script, um Villager (PID 0x01000003), um Tough Lil Gecko e uma Spear (PID 7). O garoto fica em 23894 e o gecko em 23491; um cão em 23491 só é criado se `MVAR 7` ainda for 0.
  - Por fim vira o gecko para o garoto (`anim 1000`), põe a lança no garoto e mata os três (`kill_critter 62/62/61`).
  - Os mortos ficam como `DefeatedCritter.ByScript`, sem XP. A lança é saqueada do corpo (`ItemTransferSession.InstallSpawnedBodies`).
  - O CE roda o script do mapa antes dos críticos (`map.cc`). Por isso a visibilidade do Smoke vem da entrada anterior: o `map_enter_p_proc` do `acdog` o esconde com `GVAR 191 == 0`. Esse estado fica salvo em `SavedScriptWorld.Hidden`, que é opcional. Um save antigo que entrou em argarden antes da missão restaura o Smoke escondido.
- **Pele de gecko:** o `destroy_p_proc` do `acgecko` (@2912) cria a Gecko Pelt (PID 276) no corpo quando o jogador tem Gecko Skinning (perk 73). Hoje nenhuma missão concede esse perk (ele vem de Klamath), então o ramo só é exercitado no teste sintético, com o perk injetado.
- **Explosivos:** `ApplyExplosion` agora atinge também os críticos de script (aldeões e geckos), e as mortes rodam o `destroy_p_proc`. O `damage_p_proc` não liga o `GVAR 7`. No CE, o atacante do ataque de explosão é o objeto da explosão (`attackInit(attack, explosion, …)` em `actions.cc`), e esses procs testam `source_obj == dude_obj`.
- **Relatório real** (`--arroyo-hostility-report`, `ARROYO_HOSTILITY_OK`):
  - Um aldeão que flagrou o jogador plantando correu de 22698 para 21708 (`LVAR 5`: 2 → 1), sem atacar.
  - Num mundo novo, uma explosão de 80 matou um aldeão: carma de 0 para −10, `GVAR 7` em 0.
  - Recusado, Nagor saiu.
  - Em argarden, o `Kill_Brat` destruiu o Smoke (`GVAR 191 = 4`, `MVAR 7 = 1`). Deixou o garoto com a lança e o gecko virado para ele (rotação 3), sem criar cão. A lança foi saqueada, e o save restaurou igual.
  - Continuam passando `PROLOGUE_DIALOGUE_CHAIN_OK`, `PROLOGUE_HERB_CHAIN_OK`, `PROLOGUE_TRAVEL_OK` e `EXPLOSIVE_PROFILE_OK`.
  - Na luta da aldeia, o carma agora cai de 0 para −13, e não mais −40. Duas mudanças contribuem: os sorteios da fuga consomem números antes da luta, e o `acvillgr` hostil passou a atacar.
- **Testes:** 2 grupos novos em [ArroyoHostilityTests.cs](../../tools/TempleInspector/ArroyoHostilityTests.cs), 653 no total.
  - A cena com `MVAR 7 == 0` cria o cão. A lança é saqueada, e o save é recusado sem o perfil verificado.
  - Sem a recusa não há cena. A pele só aparece com o perk.
- **Inferências / limites:**
  - A corrida do aldeão e a do Nagor não são animadas.
  - O passeio aleatório do `timed_event_p_proc` do `acvillgr` não é modelado.
  - Os frames de morte do `kill_critter` (62/61) são só apresentação.
  - ~~A explosão não abre combate nem dá XP~~: resolvido na seção 3l.

## 3j. A Anciã no próprio `ahelder.int` e os Talking Heads da vila (décima fatia)

- **A Anciã no motor INT ([WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)):** o `ahelder.int` vanilla (20658 bytes, hash `7B33E32F…`) virou programa de diálogo **opcional** (`ScriptDialogueProfile.OptionalPrograms`). Com hash diferente, como no RPU, a Anciã continua na consulta destacada, e os outros diálogos não são recusados. O `talk_p_proc` inteiro roda pelo bytecode. No mapa 4, estes são os ramos e nós do prólogo:
  - **Abertura do `talk_p_proc`:** cálculo de reação (`LVAR 0`–`3`), `Node014` (fala flutuante com `LVAR 5`) e `Node017`–`Node020` (cobrança depois de 90, 180, 270 e 360 dias).
  - **Por condição do jogador:** `Node002` (Inteligência < 4: só o cantil, `LVAR 8`) e `Node003`/`003a`/`003b` (`LVAR 1 < 0`, persuasão por Diálogo > 45 e Carisma > 7).
  - **Primeira conversa e conversa repetida:** `Node001` e `Node004`.
  - **Opção condicional:** `Node005`, só com o Vault 13 conhecido (`metarule 17, 11`).
  - **Respostas de cada opção:** `Node006`–`Node008` e `Node013`.
  - **Ramo do Templo e de Klamath:** `Node009`–`Node012`. O `Node011` marca Klamath com `mark_area_known(0, 2, 1)`.
  - **Entrega:** `Node015` dá as caps e o cantil, e `Node016` encerra.
  - Os nós `Enc*` são do Enclave, fora do mapa 4.
- **Caps (`item_caps_total` / `item_caps_adjust`, `IntDialogueMachine`):** seguem o `itemCapsAdjust` do CE (`item.cc`). Uma perda maior que o saldo devolve -1 e não muda nada. Num ganho, as unidades que outro ajuste da mesma conversa tirou chegam primeiro. Assim as 152 caps do próprio inventário da Anciã (offset 126820) passam ao jogador pelo ledger de itens de script, e o cantil (PID 267) é criado pelo `create_object_sid`. Caps dentro de contêineres carregados ficam fora do subconjunto.
- **`LVAR 10`/`LVAR 11` (fato do bytecode):** o script lê além dos 10 locais declarados em `scripts.lst`. O CE não limita locais por script (`scriptGetLocalVar` lê o pool do MAP em offset + índice), e o `arvillag.map` vem com todos os blocos em -1 (`--map-locals`). Os blocos nascem no primeiro acesso:
  - os scripts de item e o `start` dos `acvillgr` alocam no `map_enter`;
  - os demais alocam no primeiro `critter_p_proc`, num rodízio de um crítico por tick (`_script_chk_critters`) cujo contador nunca é zerado.
  - Em 18 das 21 posições de partida o bloco da Anciã é o último. Aí essas leituras caem fora do pool (-1) e as escritas são descartadas; é o que o runtime modela (`ScriptDialogueProfile.TrailingLocals`). Por isso o `Node009` sempre diz 138 ("What do you need?").
  - Nas outras 3 posições, a posição seria a `LVAR 0` da Morlis. **Inferência documentada.**
- **Saves antigos:** a consulta destacada (CONT-007, `SavedElderState`/`SavedElderInventory`) continua intacta para restaurar saves v10–v14.
  - Na primeira conversa pelo script, os locais 0–9 e os globais que ela gravou (531, 452) viram as variáveis do script (`SeedElderFromLegacy`). Com `LVAR 7 = 1` o `Node015` não roda de novo, e o recibo legado continua dono dos itens entregues ou pendentes.
  - O fingerprint do perfil ganhou uma base sem os programas opcionais (`BaseFingerprint`), então saves anteriores restauram.
- **Talking Heads ([ScriptNpcDialogueSession.cs](../../src/Preview/ScriptNpcDialogueSession.cs)):** só a Anciã (cabeça 3, fundo 19) e o Hakunin (cabeças 10 e 12) chamam `start_gdialog` com cabeça. Os outros NPCs passam -1.
  - Um NPC com script verificado e talking head no catálogo abre na `NpcDialogueWindow` do Gemini, agora movida pela própria conversa INT. A voz de cada fala sai da chave `{audio}` da linha do `.msg` (o motor passou a expor `ReplyMessage`).
  - A janela clássica continua para Morlis, Nagor, Mynoc e Lucas.
  - **Expressão da cabeça (`TalkingHeadMoodRules`, `game_dialog.cc` do CE):**
    - Ao abrir, o `start_gdialog` com cabeça lê a `LVAR 0` do personagem (`reactionGetValue`) e a traduz por `reactionTranslateValue`: acima de 10 boa, acima de -10 neutra, abaixo disso ruim.
    - Cada opção escolhida desloca a expressão um passo pela reação do `giq_option` (`_gdProcessChoice` → `_talk_to_critter_reacts`). No CE, 49 é GOOD e sobe, 51 é BAD e desce, 50 não muda.
    - O `TalkingHeadView` toca as transições entre bom, neutro e ruim. As animações "muito bom" e "muito ruim", usadas quando a expressão já está no extremo, não são tocadas.
    - Na Anciã real, a `LVAR 0` vale 35 na abertura, então a cabeça começa boa. As reações do `Node001` são 51/49/50.
    - A cor das opções com o perk Empathy também não é modelada.
  - O botão de troca fica desligado (o `gdialog_barter` é do PRL-03).
- **Relatório real** (`--elder-dialogue-report`, `ELDER_DIALOGUE_OK`):
  - Primeira conversa: `Node001` → `Node015` → `Node016`, com +152 caps e o cantil (`LVAR 7 = 1`, GVAR 531 = 1, 452 = 2, 619 = 1).
  - Conversa repetida: `Node004` → `Node009` → Klamath (marcada como conhecida) → GECK → Vault 13 → `Node016`.
  - Após 91 dias aparece o `Node017`. Com Inteligência 3, o `Node002` dá o cantil sem caps.
  - Com a reação levada a `LVAR 1 = -1`, entra o `Node003`.
  - Uma corrida real do Templo chega a Arroyo e grava a missão pela consulta destacada. O save restaurado continua no `Node004`, sem `Node015` e sem segunda entrega.
  - Cada save restaura igual.
- **Headless:** `PROLOGUE_ELDER_OK` (a Anciã no talking head, com a entrega do `Node015`), e o Hakunin passa a falar pelo talking head em `PROLOGUE_VILLAGERS_OK` e `PROLOGUE_PLANTS_OK`. **Testes:** 3 grupos em [ElderScriptTests.cs](../../tools/TempleInspector/ElderScriptTests.cs) (caps, fingerprint e expressão da cabeça), 656 no total.

## 3k. A vila na RPU, fonte de verdade (décima primeira fatia)

A RPU recompilou os 13 scripts da vila (bytecode menor, sem `checkPartyMembersNearDoor`, com opcodes do sfall) e mexeu em conteúdo. Cada script RPU é aceito pelo hash exato, e o comportamento reproduzido em C# foi relido no bytecode RPU, com spans-chave conferidos. O Vanilla continua aceito onde já estava verificado.

- **Motor (`IntDialogueMachine`):**
  - Ganhou os opcodes do sfall que a RPU usa, como o CE os implementa (`sfall_opcodes.cc` / `sfall_arrays.cc`): `abs` (`0x81ED`), `bwand`/`bwor` (`0x8040`/`0x8041`) e os arrays `temp_array`/`stack_array`/`scan_array` (`0x8233`/`0x8257`/`0x8239`).
  - **Correção:** o `push_base` agora retira a contagem de argumentos e posiciona a base abaixo deles (CE `opPushBase`), e toda entrada de procedimento empurra essa contagem (CE `_executeProcedure`). Antes sobrava um 0 na pilha. No Vanilla isso não aparecia, mas a RPU usa o retorno de procedimento dentro de um `if` e saltava para o endereço 0.
  - Os globais de cada instância de script persistem entre execuções até sair do mapa ou carregar um jogo, como no CE (fora do save).
  - `dialogue_system_enter` (`0x80F9`) pede o diálogo do próprio NPC (CE `scriptsRequestDialog`).
  - Uma recusa do motor traz as últimas instruções executadas no motivo.
- **Perfil (`ScriptDialogueProfile`):** `RpuPrograms`, `RpuSkillPrograms` e `RpuOptionalPrograms`. O ajuste do `LVAR 10`/`11` passa a valer pelo hash, só para a Anciã Vanilla: a RPU declara `local_vars=12`, então o `Node009` diz 137 na primeira vez.
- **Diferenças da RPU (fatos do bytecode):**
  - **`acdog`:** esconde o Smoke com `GVAR 191` 0 **ou 3**. A partir do dia 360 grava `GVAR 191 = 6`, salvo se ele foi resgatado (5), e se destrói; o `destroy_p_proc` deixa `GVAR 191 = 4` e `MVAR 7 = 1`.
  - **`argarden`:** o ciclo do `MVAR 5` é 18682 → 22920 → 27490. Ervas e Little Geckos caem a `random(0,3)` hexes, e Tough Lil Geckos a `random(0,6)`. O `Kill_Brat` **não destrói** o cão: cria o garoto, o gecko e, com `MVAR 7 == 0`, o cão (mortes 63/63/62).
  - **Hostilidade:**
    - O ramo do `GVAR 7` exige visão (equivalente ao `FindEncounter`).
    - Os índices de global no `map_enter` variam.
    - O Hakunin passa a atacar quem ele flagra (`LVAR 5 == 2`).
    - A fuga do `acvillgr` é a mesma.
  - **Morlis:** um flagrante enquanto ela guarda a pederneira (278) não arma ataque. O `pickup_p_proc` liga o global 8 do script e pede diálogo, e a conversa abre no `Node017` ("What do you think you are doing, child?"). `StealEnd.Dialogue` leva essa conversa, e o Preview a abre.
  - **Sem mudança de lógica:** Spore Plants, poço e Jordan.
  - **Nagor:** a saída é a mesma, mas no `arvillag` RPU nenhuma rota chega a 9114 a partir do hex dele (15487). Como no CE, a corrida não começa e ele fica na vila. As portas não mudam isso (seção 3l).
- **Contador de furtos do Hakunin RPU (`MVAR 0` do mapa 4):** o `critter_p_proc` dele avisa com 1 e com 3 (float 12:300) e pune com 5 (float 12:301, `LVAR 5 = 2`). Em cada caso grava o valor par seguinte (2, 4, 6), e o `destroy_p_proc` grava 6. Ele espera que outro script some 1 a cada furto.
  - **Fato verificado (busca de padrão em toda a instalação RPU):** nenhum script incrementa o `MVAR 0` (`set_map_var(0, map_var(0) + k)`) nem grava nele um valor literal ímpar. A busca cobriu `mods/rpu.dat`, `master.dat`, `sfall.dat`, os demais `.dat` de `mods/` e `data/scripts`. Fora o `ahhakun`, só gravam esse índice scripts de outras cidades (`abbill`, `abpetson`, `aichest` e outros), cada um no próprio mapa.
  - Nos dados RPU, portanto, os avisos e a punição nunca disparam. O ramo segue rodando pelo bytecode, como no CE.
  - **Limite:** um incremento escrito de outra forma (expressão computada ou opcode do sfall) não seria pego por essa busca.
- **Limites:**
  - Na RPU as Spore Plants são mais fortes (40 HP): com a lança comum, o jogador da cadeia isolada perde, mas na cadeia completa vence com a lança afiada.
- **Relatórios reais na RPU e no Vanilla:** `PROLOGUE_DIALOGUE_CHAIN_OK`, `PROLOGUE_HERB_CHAIN_OK`, `ARROYO_HOSTILITY_OK` (na RPU, com o flagrante da Morlis), `ELDER_DIALOGUE_OK`, `PROLOGUE_TRAVEL_OK` e `EXPLOSIVE_PROFILE_OK`.
  - Na RPU, a corrida real do Templo para a continuação legada da Anciã usa os pré-criados quando o personagem neutro morre nas armadilhas RPU. A consulta legada usa os offsets RPU (10960, 16468).
- **Testes:** 659 grupos, entre eles `RunRpuMotor` (o retorno num `if`, `abs`, `bwand`/`bwor`, os arrays e os globais persistentes até um load).

## 3l. Explosões, pederneira da Morlis e rota do Nagor (décima segunda fatia, RPU)

- **`_report_explosion` (CE `actions.cc`, `e97087b`):** o explosivo plantado detona com o dude como origem. O `_queue_do_explosion_` passa `gDude` ao `actionExplode`.
  - **XP:** cada morte dá ao jogador o XP do PRO (`critterGetExp`), salvo se a explosão também matou o dude (`_combat_give_exps` retorna nesse caso).
    - Fora de combate, os cadáveres entram em `DefeatedCritter` com `Trapped: false`, o que mantém a checagem de XP do checkpoint.
    - Em combate, a morte é `CombatantDied` com `CombatSession.ExplosionKiller`.
  - **Sobreviventes:** cada um recebe o dude como `whoHitMe` (`_critter_set_who_hit_me`; os times diferem). Pelo `reactionSetValue(-3)`, o LVAR 0 do script verificado passa a -3. Nos aldeões, o LVAR 0 é a reação que o `talk_p_proc` lê. No `acgecko`, o teste é `LVAR 0 == 1`, então -3 não provoca. O `damage_p_proc` não roda, porque a origem do dano é o objeto da explosão; por isso o `GVAR 7` não muda.
  - **Combate:** fora de combate, `WorldSession.ExplosionEncounter` monta a luta que o CE pede com `scriptsRequestCombat`. Ataca primeiro o primeiro sobrevivente atingido (o `anyDefender`), contra o dude. Os demais atingidos entram engajados, os hostis que o veem entram como no `FindEncounter`, e o resto dos critters de script entra passivo. O Preview abre essa luta quando o andador para num hex inteiro.
  - **Fatos do relatório RPU:** matar o aldeão dá +100 XP. O sobrevivente vai de LVAR 0 = 0 para -3, o `GVAR 7` fica em 0 e a luta tem 11 combatentes, iniciada por ele.
- **Pederneira da Morlis (RPU `acmorlis.int`, `MorlisFlintProfile`):** o começo do `critter_p_proc` diz:
  `if (not obj_is_carrying_obj_pid(self, 278) and LVAR 9 == 0) LVAR 9 = 1; else if (obj_is_carrying_obj_pid(self, 278) and LVAR 9 == 1) LVAR 9 = 0`.
  - O span é conferido no bytecode, com os saltos.
  - Roda quando o tempo passa na vila e antes de qualquer procedimento dela (conversa, `pickup_p_proc`, `damage_p_proc`). No CE, o `critter_p_proc` roda continuamente fora de combate.
  - O `talk_p_proc` e os `Node004`/`Node005`/`Node006` leem o LVAR 9 pelo próprio bytecode.
  - No relatório RPU, o LVAR 9 vai de 0 para 1 depois de furtar a pederneira e volta a 0 ao plantá-la de volta.
- **Rota do Nagor (CE `animation.cc`):** o `pathfinderFindPath` deixa um bípede ou robô que não seja gecko atravessar portas destrancadas (`canUseDoor`). No caminho, ele as abre com `_obj_use_door`. `WorldSession.CritterPathBlocked` segue essa regra.
  - Na RPU, o hex 15487 (7.396 hexes alcançáveis) fica separado do 9114 (30.720) por 331 blockers de cenário PID `0x02000158` (FID `0x02000015`) e pedaços de parede, nenhum deles porta. Mesmo sem o teto de 2000 nós, não há rota.
  - No Vanilla, a rota existe sem portas.
  - Abrir portas no meio da corrida não é modelado. Uma corrida que precisasse disso não é feita, e o relatório falha se algum dado passar a exigi-la.
- **Testes:** 668 grupos, entre eles o novo de `_report_explosion` (em combate, letal e fora de combate com checkpoint). `ARROYO_HOSTILITY_OK` na RPU e no Vanilla.


### 3m. PRL-04: corridas e cão seguindo desenhados (21/11/2026)

- **Corridas (`animate_move_obj_to_tile`, flag 1 = correr):** a fuga do `acvillgr` e a saída do Nagor agora registram o caminho do CE.
  - O registro é `CritterRun`, feito em `RecordCritterRun` e consumido em `TakeCritterRuns`, no arquivo [WorldCritterRuns.cs](../../src/Runtime/WorldCritterRuns.cs).
  - O estado do mundo não muda: ele continua no fim da corrida.
  - O Preview ([CritterRunPreview.cs](../../src/Preview/CritterRunPreview.cs)) desenha o corpo hex a hex, no ritmo de corrida, com o clipe e a direção dados pelo movimento (`UpdateRig`).
  - Nagor continua desenhado, sem colisão, até chegar a 9114, e então some.
  - Um combate encerra as corridas onde o mundo já está.
- **Smoke seguindo (`acdog` `critter_p_proc`, igual no Vanilla e na RPU):**
  - Em argarden, com `LVAR 0 == 1`, ele vai para um hex a `random(1,3)` do jogador, na direção `random(0,5)`. Corre se o destino estiver a mais de 5 hexes; senão, anda.
  - A rota é `CritterMovePath`: pathfinder do CE com a5 = 0, então um destino bloqueado não é recusado, mas também não é ocupado.
  - Ele só planeja de novo quando chega, porque o CE recusa um movimento novo enquanto o anterior toca (`_check_registry`).
  - Ele é desenhado sem colisão: o mundo o mantém no grupo, fora do mapa.
  - **Inferência:** o intervalo entre planos (0,5 s) aproxima o `_script_chk_critters` do CE, que roda um script de critter por tick de fundo. O aleatório é só de apresentação e não é salvo.
- **Verificação:**
  - `--arroyo-hostility-report` (RPU e Vanilla): a corrida da fuga vai do hex do aldeão até onde ele fica; a do Nagor termina em 9114 e só existe quando há rota (na RPU, nenhuma); o movimento do Smoke em direção ao jogador para ao lado dele.
  - `--prologue-test`: `PRL04_CRITTER_RUN_OK` (corpo entre o 1º e o 2º hex, clipe em movimento, fim no último hex) e `PRL04_SMOKE_FOLLOW_OK` (cão desenhado sem colisão, até 4 hexes do jogador depois de ele andar).
- **Passeio do `acvillgr` ([WorldVillageWander.cs](../../src/Runtime/WorldVillageWander.cs), `VillageWanderProfile`, Vanilla e RPU):**
  - **Sorteio:** fica no fim do `critter_p_proc`, que roda em toda chamada: `random(0,100) == 1` sem timer pendente → `add_timer_event(game_ticks(random(5,9)))`.
  - **Passeio:** o `timed_event_p_proc` anda (flag 0) até um hex a `random(3,7)` na direção `random(0,5)`. Quando o aldeão está a 30 hexes ou mais de casa (`LVAR 7`, que o `start` grava com o hex do mapa), o hex é escolhido em volta de casa.
  - **Verificação:** os dois trechos de bytecode são conferidos, com seus saltos, antes de qualquer aldeão passear.
  - **Gatilho:** o passeio roda no `AdvanceTime` com o mesmo gerador do passeio do Templo. Fica fora de combate e de diálogo; no CE, `_script_chk_timed_events` também não roda com o diálogo aberto.
  - **Posição:** o aldeão fica onde parou como sobrevivente (`SurvivingCritter`), que o checkpoint já salva e restaura. O formato do checkpoint não muda.
  - **Apresentação:** a caminhada passa ao Preview por `TakeCritterRuns`.
  - **Inferência:** a cadência do `critter_p_proc`. O CE roda um script de critter por tick de fundo, com limite de 60 por segundo; com N scripts de critter no mapa, cada um roda a cada N/6 ticks de jogo.
  - **Limite:** o timer pendente e a flag do script não são salvos. Um passeio que ainda não começou some numa recarga, mas a posição em que o aldeão ficou é salva.
- **Smoke em casa na vila (`acdog`, ramo do mapa ≠ argarden, Vanilla e RPU; `SmokeAtHome`):**
  - Com `LVAR 0 == 2`, o CE levou o cão do grupo para a vila. Lá, com `random(0,49) == 1`, ele vai para um hex a `random(1,3)` de `Nagor_Tile`. O `acnagor` grava esse valor com o próprio hex a cada `critter_p_proc`.
  - Ele corre se o destino estiver a mais de 5 hexes; senão, anda.
  - O Preview desenha um corpo próprio para ele, sem colisão, porque o registro continua no argarden. Ao chegar com o jogador, ele aparece ao lado do jogador.
  - Ele não aparece se um script o tirou de cena (`Kill_Brat`, dia 360 da RPU) ou se o Nagor não está na vila.
- **Verificação do passeio e do Smoke em casa:**
  - `--arroyo-hostility-report`, seção `Strolls` (RPU e Vanilla): sem sorteio ninguém anda. Com sorteio, os 5 aldeões andam pelo caminho do CE até perto de casa, ficam lá como sobreviventes e o save restaura igual.
  - `--prologue-test`: `PRL04_SMOKE_HOME_OK`.

## 4. Fatos auditados ainda não integrados (próximas fatias)

Nenhum fato auditado da vila está pendente: o passeio do `acvillgr` e o Smoke em casa entraram na seção 3m.

**Furtar / Ciência / Plantar:** ativos (seções 3f e 3h). Um flagrante inicia combate com os NPCs cujo `critter_p_proc` ataca (seção 3h); o `acvillgr` foge (seção 3i). Explosivos ferem e matam aldeões e geckos (seção 3i), dão o XP das mortes e abrem combate com o primeiro sobrevivente (seção 3l).

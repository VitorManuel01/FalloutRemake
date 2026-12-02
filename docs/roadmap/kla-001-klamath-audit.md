# KLA-001 — Klamath: auditoria multi-mapa

> **Encerrado em 27/11/2026:** fatias 1–38 no `main` (`a9f4b33`..`d44df18`); o que ficou de fora está na [seção 44](#44-encerramento-do-kla-001-27112026).
> **Worktree:** Claude (`agent/claude-work`), 21/11/2026. Não integrado. Fatia 1: auditoria (a9f4b33). Fatia 2: travessia (seção 6). Fatia 3: portas (seção 7). Fatia 4a: conversas dos mercadores e do Torr (seção 8).
> **Ferramenta:** `--klamath-report` ([KlamathAudit.cs](../../tools/TempleInspector/KlamathAudit.cs)). Reusa a auditoria por mapa do PRL-01 ([ArroyoPrologueScriptAudit.cs](../../tools/TempleInspector/ArroyoPrologueScriptAudit.cs), saída do `--prologue-script-report` idêntica byte a byte).
> **Leitura estática:** nada é executado. Alcançabilidade e ordem de ramos são inferência.

## 1. Mapas e entradas (fato verificado, RPU)

**Mapas** (`maps.txt`, `map_name=kla*`):

| ID | Mapa | Nome | Script do mapa | Entrada (elev, hex) | MVARs | Objetos com script |
|---:|---|---|---|---|---:|---:|
| 9 | `kladwtwn` | Klamath Downtown | `kladwtwn.int` | 0, 25075 | 20 | 94 |
| 10 | `klamall` | Klamath Mall | `klamall.int` | 0, 28291 | 18 | 54 |
| 11 | `klaratcv` | Klamath Rat Caves | `klaratcv.int` | 0, 20100 | 5 | 50 |
| 12 | `klatoxcv` | Klamath Toxic Caves | `klatoxcv.int` | 0, 20100 | 18 | 35 |
| 13 | `klatrap` | Klamath Trapping Caves | `klatrap.int` | 0, 14289 | 0 | 15 |
| 14 | `klagraz` | Klamath Grazing Area | `klagraz.int` | 0, 21937 | 20 | 19 |
| 48 | `klacanyn` | Klamath Canyon | `klacanyn.int` | 0, 21871 | 19 | 2 |

**Entradas da cidade** (`city.txt`, área 2, posição 373,122 no mapa-múndi): seis entradas.
- Só Downtown começa `On`.
- Mall, Rat Caves, Trapping Caves, Grazing Area e Canyon começam `Off`.
- As Toxic Caves são a área 23, separada da cidade.

**Grafo de saídas** (exit grids):
- **Downtown (9):** é o centro. Liga ao Mall (10), à Trapping Caves (13) e ao Canyon (48), e tem saída para o mapa-múndi.
- **Mall (10), Trapping Caves (13), Grazing (14) e Canyon (48):** cada um volta só para o Downtown.
- **Toxic Caves (12):** sai para o mapa-múndi.
- **Rat Caves (11):** não tem exit grid. Entra-se pelo bueiro (`Manhole`, hex 10690) e pela escada (hex 13469) do Mall, e sai-se pelas escadas de volta ao Mall. Escadas de mão com mapa 0 trocam de elevação dentro do próprio mapa (fato verificado: `Ladders` do relatório e `useLadderDown`/`useLadderUp` do CE, seção 6).
- **Grazing (14):** ninguém chega lá por exit grid. O `kcdunton` e o `kctorr` fazem `load_map(14, 13)` no diálogo da missão dos brâmanes.
- **Saídas para o mapa 0** (`desert1`, tile 0): 15 hexes no Downtown e 3 nas Toxic Caves, só na RPU. No CE, `mapSetTransition` troca o mapa 0 por -2, então essas saídas abrem o mapa-múndi (fato verificado no código do CE, seção 6). O `arbridge` da RPU também tem 28 hexes assim.

## 2. O que as próximas fatias precisam (fato verificado, RPU)

- **Companheiros:** só o `kcsulik.int` chama `party_add` (`Node800` e `Node1100`) e `party_remove`.
  - **O Vic não entra no grupo em Klamath.** Em Klamath há só a porta da casa dele (`kivicdor.int`). Que ele fique no Den é inferência pelo jogo original, não verificada aqui.
  - Isso corrige o CMP-001, que dizia "Sulik/Vic em Klamath".
- **Escambo:** `gdialog_barter` em `kcdunton`, `kcmaida`, `kcsajag` e `kcslim`.
- **XP de missão** (literais de `give_exp_points`):
  - Maida: 500.
  - Smiley: 1000, em `leave_player`.
  - Sulik: 500.
  - Ardin: 300.
  - Keeng Ra'at: 300, em `destroy_p_proc`.
  - Duntons: 250 e 150.
  - Torr: 200.
  - Sajag: 100.
  - Grazing: 250, na saída do mapa.
  - Suportes de madeira das Rat Caves (`ktcavn1`–`4`, elevação 2, perto do Keeng Ra'at): 600 cada.
  - Portas e caixas: 25 a 85, por arrombar ou desarmar.
- **Áreas marcadas** (`mark_area_known`):
  - área 1 (Den): Bob, Jenny, Maida, Sajag e Torr;
  - área 18: Sulik;
  - área 23 (Toxic Caves): Ardin.
- **Elenco:** 46 criaturas no Downtown (Sulik, mercadores, crianças, brâmanes, o cão `kcyellow`).
  - O Mall tem 16 ratos e os tramperos.
  - As Rat Caves têm o Keeng Ra'at e 44 roedores.
  - As Toxic Caves têm 14 geckos dourados ou pequenos, o Smiley e um Sentry Bot.
  - A Trapping Caves tem 13 geckos.
  - A Grazing tem 7 radscorpions e 4 brâmanes.
  - O Canyon tem o Mr. Handy (`kcrob`).
  - Contagens por mapa, PID e script no relatório (`Rosters`).
- **Interpretador INT:** Klamath usa 61 scripts na RPU (o prólogo usa 35, contando os mapas 3, 126, 4, 35 e 5).
  - Há 14 opcodes que nenhum script do prólogo usa, e o `IntDialogueMachine` precisa deles antes de rodar esses diálogos.
  - Os nomes abaixo vêm da posição na tabela do fallout2-ce (inferência), exceto os já rastreados pela auditoria:

| Opcode | Nome | Scripts (ex.) |
|---|---|---|
| `0x80C9` | `obj_item_subtype` | `kcsulik`, caixas `kibbox`/`kidbox`/`kisbox` |
| `0x80CF` | `tile_in_tile_rect` (só na RPU) | `ktcavn1`–`4` (suportes das Rat Caves) |
| `0x8129` | `gdialog_barter` | `kcdunton`, `kcmaida`, `kcsajag`, `kcslim` |
| `0x8151` | `critter_is_fleeing` | `hcsulvan`, `kcbgirl`, `kcjenny`, `kcsally` |
| `0x80C8` | `obj_type` | caixas |
| `0x81AC`, `0x8231`, `0x8256` | sfall (só na RPU; nome a confirmar no CE) | caixas |
| `0x80E4` | `load_map` | `kcdunton`, `kctorr` |
| `0x80EE` | `kill_critter_type` (só na RPU) | `kladwtwn`, `klagraz` |
| `0x8044` | `floor` | `kcsulik` |
| `0x80A6` | `get_pc_stat` | `zcgecko` |
| `0x80FD` | `radiation_inc` | `zcgecko` |
| `0x8134` | `game_ui_enable` (só na RPU) | `kcsulik` |

## 3. Vanilla (compatibilidade)

- **`klaratcv` (11) e `klagraz` (14):** no Vanilla, os dois têm `MapIndex = -1` no cabeçalho. O `MapCatalog.Load` os recusa ("MAP header ID differs"), e o relatório os lista em `Refused`. A RPU corrigiu os dois cabeçalhos (11 e 14).
- **Os outros 5 mapas:** são auditados nas duas instalações, com 47 scripts no Vanilla.
- **Opcodes:** o Vanilla usa 9 opcodes fora do prólogo. Não usa os 6 marcados "só na RPU" na tabela. Em troca, usa o `0x8110` (`reg_anim_animate_reverse`, inferência) no `zcbrahmn`.
- **Inferência:** para jogar esses dois mapas no Vanilla, o carregamento teria de aceitar o -1. Como a RPU decide e já está correta, isso fica fora do escopo.

## 4. Testes

- **`--klamath-report`:** `KLAMATH_AUDIT_OK` na RPU (7 mapas, 61 scripts) e no Vanilla (5 mapas e 2 recusados, 47 scripts).
- **`--self-test`:** 682 grupos, com o novo `KLA-001 city.txt entrances` ([KlamathTests.cs](../../tools/TempleInspector/KlamathTests.cs)).
- **`--prologue-script-report`:** a saída tem o mesmo SHA-256 antes e depois da refatoração.

## 5. Próximas fatias

1. **Travessia viva** entre os 7 mapas, com save/load (feita em parte: seção 6):
   - generalizar `WorldEntries`, a travessia e `PrologueWorldMap`/`WorldMapTravel` para além do Downtown;
   - entrada das Rat Caves pelas escadas do Mall e `load_map` para a Grazing;
   - as entradas `Off` do `city.txt` acendem com `mark_area_known` ou por ter visitado o mapa (inferência; verificar no CE).
2. **Opcodes da tabela acima** no `IntDialogueMachine`, com testes por script.
3. **Diálogos e escambo** dos mercadores (Maida, Sajag, Slim, Duntons) pelo motor do PRL-02/PRL-03. Os diálogos estão feitos (seção 8). O escambo espera o reabastecimento das caixas.
4. **Sulik** (`kcsulik`: `party_add` em `Node800`/`Node1100` e 500 XP em `Node915`; o sentido de cada nó ainda não foi lido). Isso destrava o inventário individual do CMP-001.

## 6. Fatia 2 — travessia (fato verificado, salvo onde indicado)

**Regras do CE lidas no código** (`fallout2-ce`, `main`):
- **Escadas de mão** (`proto_instance.cc`, `useLadderDown`/`useLadderUp`): se `destinationMap != 0`, carregam o mapa; senão, movem o jogador no mesmo mapa e mantêm a rotação. Escadas comuns (`useStairs`) usam `> 0`. Um `use_p_proc` do objeto pode sobrepor o uso padrão.
- **Tile empacotado** (`obj_types.h`): tile nos bits 0–25, rotação em 26–28, elevação em 29–31; -1 é "sem destino".
- **Mapa 0 vira mapa-múndi** (`map.cc`, `mapSetTransition`): a transição para o mapa 0 é trocada por -2. Os exit grids (`object.cc`, `objectSetLocation`) passam o destino cru.
- **Entradas da cidade** (`worldmap.cc`, `wmMapMarkMapEntranceState`): cada transição por exit grid ou escada liga a entrada do mapa de destino; elevação -1 vale para qualquer uma. As entradas de Klamath têm todas elevação e tile -1, então a chegada usa a entrada do próprio mapa (`mapLoad`).
- **`load_map`** (`interpreter_extra.cc`, `opLoadMap`): carrega o mapa com elevação, tile e rotação -1 (entrada do próprio mapa). Não liga a entrada da cidade. O 2º argumento só grava `GVAR_LOAD_MAP_INDEX`.
- **Botões do mapa da cidade:** entradas com x/y -1 (Rat Caves, Grazing, Canyon) não aparecem (inferência: lido só no resumo de `wmTownMap`).

**Runtime:**
- `PrologueWorldMap.KlamathMaps` e `CampaignMaps` incluem os 7 mapas. `KlamathEntrances` traz as 6 entradas do `city.txt` (igual na RPU e no Vanilla) ([WorldMapTravel.cs](../../src/Runtime/WorldMapTravel.cs)).
  - `KlamathEntranceOpen`: o Downtown sempre; o Mall e a Trapping Caves depois de entrar no mapa. Rat Caves, Grazing e Canyon nunca, por não terem botão.
  - O mapa-múndi abre de qualquer mapa de Klamath com saída para ele, menos as Toxic Caves (a área 23 ainda não é modelada).
- **Exit grid para o mapa 0:** abre o mapa-múndi como o -2 ([TempleTravel.cs](../../src/Runtime/TempleTravel.cs)).
- **`TempleTravel.InspectLadder`/`UseLadder` e `WorldSession.Ladders`/`InspectLadder`/`UseLadder`** ([WorldSession.cs](../../src/Runtime/WorldSession.cs)):
  - o jogador precisa estar ao lado, na mesma elevação;
  - escada com script é recusada (`Invalid`), porque o `use_p_proc` não é executado;
  - mapa negativo (-1/-2) numa escada é recusado;
  - a chegada a outro mapa passa por `ArriveFromTransition`, o mesmo caminho do exit grid.
- **`WorldSession.LoadMapFromScript(map)`:** é a transição do `load_map`. Ainda nenhum diálogo a chama: os diálogos do Dunton e do Torr são a fatia 3. O `GVAR_LOAD_MAP_INDEX` não é gravado.
- **Apresentação:** clicar numa escada leva o jogador até o lado e a usa (`FriendlyInteractionPreview`, `TempleTravelPreview.UseLadder`). A chegada reusa o `FinishArrival` do exit grid.
- **Mapa-múndi:** as entradas de Klamath na janela acendem pelo `KlamathEntranceOpen` ([WorldMapUiModel.cs](../../src/Preview/WorldMapUiModel.cs)), não só pelo `On` do `city.txt`.

**`--klamath-travel-report`** ([KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)), começando no Downtown:
- **RPU (`KLAMATH_TRAVEL_OK`, 25 saves/loads iguais):**
  - Downtown ↔ Mall, Trapping Caves e Canyon;
  - bueiro do Mall → Rat Caves (11, 0, 16948, rot 3); escadas 0→2→0 e de volta ao Mall (10, 0, 11092);
  - escada do Mall → Rat Caves elevação 1; escadas 1→2→1 e de volta ao Mall (13470);
  - `load_map` 14 → Grazing (14, 0, 21937) e saída de volta;
  - mapa-múndi pelas saídas -2 e 0;
  - as entradas Mall e Trapping Caves, ligadas pela visita, levam à entrada de cada mapa.
- **Vanilla (`KLAMATH_TRAVEL_OK`, 12 saves):** o Downtown não tem as saídas para o mapa 0. As Rat Caves e a Grazing aparecem como `UnavailableMap` (cabeçalho -1; seção 3).
- **`OnFoot`:** cada trecho é feito a pé. O relatório abre as portas do caminho e arromba as trancas do modelo (seção 7). Só põe o jogador no lugar quando nenhuma rota existe (`Placed`).
  - Na seção 6 (antes das portas), o bueiro do Mall e a metade da elevação 1 das Rat Caves dependiam das portas com script.
  - **O canto da escada 13469/13470 do Mall** fica isolado mesmo com todas as portas abertas: é o único trecho `Placed`. A fatia 37 (seção 42) mostrou que esse canto é o fundo de Trapper Town (2617 hexes atrás das paredes da coluna 82), alcançado pelos túneis das Rat Caves.
- **`--self-test`:** dois grupos novos, `KLA-001 ladders` e `KLA-001 Klamath travel` ([KlamathTests.cs](../../tools/TempleInspector/KlamathTests.cs)).
- **`--klamath-test`** (Godot headless, só na RPU; passo `godot-klamath` do `Validate-Temple.ps1`), marcador `KLA001_TRAVEL_OK` ([KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)): ver a seção 7.

**Ainda não é gameplay completo:**
- a Grazing depende do diálogo do Dunton e do Torr;
- as Toxic Caves dependiam do diálogo de Ardin e da área 23 no mapa-múndi. A fatia 11 integrou esse trajeto, descrito na seção 16;
- o `GVAR_LOAD_MAP_INDEX` não é gravado.

## 7. Fatia 3 — portas com script do modelo (pedido do usuário, 21/11/2026)

**O modelo** (fato verificado no bytecode RPU e Vanilla de `zimtldor`, `ziwoddor`, `zilckdor`, `ksmalldr` e `kscvdoor`; nomes dos opcodes pela tabela do CE):
- **`use_p_proc`:** com a variável da armadilha em 0 (armada), rola Traps. Com ela desarmada, uma porta trancada mostra a mensagem 203 e cancela o uso (`script_overrides`); uma porta destrancada abre e fecha pelo uso padrão do motor.
- **`map_enter_p_proc`, variante com flag:** na 1ª entrada (LVAR 3 == 0), grava LVAR 3 = 1, LVAR 0 = tranca inicial e LVAR 1 = 1 (armadilha desarmada). Depois, cada entrada tranca a porta se LVAR 0 == 0.
  - Começam destrancadas: `zimtldor`.
  - Começam trancadas: `zilckdor`, `ksmalldr` e `kscvdoor`.
- **`map_enter_p_proc`, variante do `ziwoddor`:** sem `metarule(22)` (jogo carregando), a 1ª entrada desarma a armadilha (LVAR 0 = 1), e toda entrada destranca a porta.
- **Arrombar com a perícia (só na RPU):**
  - `use_skill_on_p_proc` chama `Unlock_Lock` enquanto LVAR 0 == 0;
  - `Unlock_Lock` rola Lockpick com −20 (−60 no `kscvdoor`);
  - no sucesso, `Lockpick_Door` grava LVAR 0 = 1, destranca e dá 45 XP (85 no `kscvdoor`) uma vez (LVAR 5);
  - a falha crítica emperra a tranca.
- **Vanilla:** arromba com 25 XP e procedimentos compilados de outro jeito. No `use_p_proc`, tem um ramo morto `if (0 == 1)` para fechar a porta sozinha, que o reconhecimento aceita. O `ziwoddor` do Vanilla não bate com o modelo.

**Runtime** ([TemplateDoorProfile.cs](../../src/Runtime/TemplateDoorProfile.cs)):
- **Reconhecimento:** `TemplateDoorProfile.Match` compara instrução a instrução, com os saltos relativos ao procedimento. Só podem variar:
  - os números das variáveis;
  - o índice dos procedimentos;
  - a tranca inicial;
  - o modificador e o XP do arrombamento.
- **Estado inicial:** `Enter` aplica o `map_enter` sobre as LVARs da instância no MAP (todas 0 em Klamath).
- **Leitura dos programas:** `ScriptDialogueProfile.TemplateDoors(map)` lê os programas sob demanda (`ReadProgram`).
- **`DoorSession.UseTemplateDoors`**, só nos mapas de Klamath ([WorldSession.cs](../../src/Runtime/WorldSession.cs)):
  - a tranca do `map_enter` passa a ser a base da porta;
  - uma porta do modelo com a armadilha desarmada abre e fecha; trancada, devolve `Locked`;
  - armadilha armada, retrancar, chave, ferramenta de arrombar e alavanca continuam `ScriptRequired`.
- **Arrombamento** (`UseLockpick`):
  - pede Lockpick com o modificador do script;
  - o sucesso destranca e dá o XP; o perk Swift Learner também vale aqui (`ExperienceGained`);
  - a falha crítica emperra a tranca.
- **XP no save:** `DoorSession.TemplateExperience` deriva o XP do estado salvo. Uma porta que o `map_enter` tranca só destranca pelo arrombamento, e uma vez só. Por isso o checkpoint não muda de formato.
- **`Restore`:**
  - aceita destrancar ou emperrar só portas do modelo trancadas e com arrombamento verificado;
  - recusa trancar uma porta que começa aberta;
  - recusa destrancar uma porta emperrada.
- **Fora do escopo:** as portas do prólogo que também batem com o modelo (`doorl100` no `arcaves` e `ascrldr` no `arvillag`) continuam com o tratamento consolidado (adaptadores do Templo), sem mudar o checkpoint.

**Portas reconhecidas** (`TemplateDoors` do `--klamath-travel-report`):

| Mapa | RPU | Vanilla |
|---|---|---|
| Downtown (9) | 17 `zimtldor` e 14 `ziwoddor` abertas; 2 `zilckdor` e 1 `kscvdoor` trancadas | 18 `zimtldor` abertas; 2 `zilckdor` e 1 `kscvdoor` trancadas |
| Mall (10) | 15 `zimtldor` e 2 `ziwoddor` abertas; 1 `ksmalldr` e 2 `zilckdor` trancadas | 15 `zimtldor` abertas; 1 `ksmalldr` e 2 `zilckdor` trancadas |
| Rat Caves (11) | 1 `ziwoddor` aberta; 1 `kscvdoor` trancada | — |
| Trapping Caves (13) | 1 `ziwoddor` aberta | — |

Nenhuma porta tem a armadilha armada.

**Testes:**
- **`--self-test`:** 685 grupos, com o novo `KLA-001 template doors`. Ele cobre:
  - abrir, `Locked` e armadilha/script sem modelo recusados;
  - arrombar com o roll pedido (−20), falha, emperrar e sucesso com 45 XP uma vez;
  - save/load e três checkpoints impossíveis recusados.
- **`--klamath-travel-report` (RPU, 25 saves com o XP conferido):**
  - a pé do Mall ao bueiro, abre 21306 (sem script), `zimtldor` 22100 e 18090, e arromba `ksmalldr` 21496 (+45 XP);
  - na elevação 1 das Rat Caves, arromba `kscvdoor` 15487 (+85 XP);
  - total de 130 XP.
- **`--klamath-travel-report` (Vanilla):** chega ao bueiro abrindo um `zimtldor` (18730).
- **`--klamath-test` (Godot, RPU):** tudo a pé, sem pôr o jogador no lugar:
  - Downtown → Mall pela saída;
  - abre as 4 portas e arromba o `ksmalldr` (sucesso forçado no teste, +45 XP);
  - clica no bueiro e desce às Rat Caves; escadas 0 → 2 → 0;
  - sobe ao Mall e volta a pé ao Downtown.

**Bateria:** o `Validate-Temple.ps1` passa na RPU (32 passos, com `klamath-travel` e `godot-klamath`) e no Vanilla (31 passos).

**Próximas fatias:**
- retrancar;
- chave do `ksmalldr` (`key_unlock_door`);
- ferramentas de arrombar (`use_obj_on_p_proc`);
- armadilhas armadas;
- arrombamento no Vanilla;
- Sulik.

Os diálogos dos mercadores estão na seção 8. O escambo depende do reabastecimento das caixas (próxima fatia).

## 8. Fatia 4a — conversas dos mercadores e do Torr (pedido do usuário, 21/11/2026)

**Escopo escolhido pelo usuário:** primeiro as conversas, depois o reabastecimento. O escambo de Klamath fica fechado até as caixas rodarem o próprio script.

**Fato verificado (bytecode RPU, `mods/rpu.dat`):**
- **O estoque fica numa caixa.** Maida (`kcmaida`), Sajag (`kcsajag`) e os Duntons (`kcdunton`):
  - antes do `start_gdialog`, puxam o conteúdo da caixa com `move_obj_inven_to_obj(caixa, self_obj)`;
  - depois do `end_dialogue`, devolvem tudo com `move_obj_inven_to_obj(self_obj, caixa)`.
- **De onde vem a caixa.** O `kladwtwn.int` exporta as variáveis `klam_bucknr_box_obj`, `klam_sajag_box_obj` e `klam_dunton_box_obj`. O script da própria caixa (`kibbox`, `kisbox` e `kidbox`) grava `self_obj` nelas no `start` e no `map_enter_p_proc`.
- **O reabastecimento.** O `map_enter_p_proc` de cada caixa tem 6.070 instruções e reabastece conforme os dias passam, inclusive na primeira entrada. Ele usa arrays sfall, `create_object` e `critter_inven_obj`. O estoque original sai daí, não do MAP.
- **O Slim** (`kcslim`) fica no Mall (mapa 10), sem caixa. Com karma baixo, ele rola o próprio Barter (`roll_vs_skill(self_obj, 14, 0)`).
- **A ida à Grazing.** O `Node975` dos Duntons e o `Node020` do Torr chamam `load_map(14, 13)`. O `klagraz.int` lê o `GVAR_LOAD_MAP_INDEX` (27) e, quando ele vale 13, chama `override_map_start(17704 % 200, 88, 0, 1)`.
- **O quarto do Sajag.** O `Node950` cobra 20 caps, chama `move_to(dude, 15712, elevation(dude))` e avança 8 horas (`game_ticks(28800)`).

**Motor (fallout2-ce, lido pelo subagente):**
- `game_ticks`: segundos × 10, com negativos virando 0.
- `do_check` (`statRoll`): `random(1, 10)` ≤ estatística + modificador; só sucesso ou falha.
- `tile_distance`: 9999 se algum dos lados for −1.
- `tile_num`: −1 para objeto nulo.
- `move_to` do dude: não muda a elevação atual.
- `load_map`: grava `GVAR_LOAD_MAP_INDEX` = segundo argumento. O `mapSetTransition` só guarda a transição.
- `metarule 19` (`METARULE_MAP_KNOWN`, `wmMapIsKnown`): o mapa já foi carregado.
- `move_obj_inven_to_obj` com objeto nulo: erro de script, sem efeito.
- `gdialog_barter`: só pede a troca. A janela abre depois que o procedimento da opção retorna.
- **Inferência:** `game_time_hour` = hhmm a partir de `game_time` (36.000 ticks por hora). O `game_time.cc` não foi lido.

**O que roda agora (fato verificado):**
- **[KlamathMerchants.cs](../../src/Runtime/KlamathMerchants.cs):**
  - lista as 5 cópias RPU auditadas (tamanho e SHA-256);
  - liga cada variável exportada ao script da caixa;
  - reconhece o `override_map_start` da Grazing (`GrazingStart`, com hash e sequência de bytecode).
- **[IntDialogueMachine.cs](../../src/Runtime/IntDialogueMachine.cs):** ganhou os opcodes `0x80F2`, `0x80F6`, `0x80AE`, `0x80EC`, `0x80B6`, `0x80E4`, `0x8014`, `0x8147`, `0x8129`, `0x80D4`, `0x80D2` e o `metarule 19`.
- **[WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs):** as 5 conversas entram no perfil só como cópias RPU auditadas.
  - O `BaseFingerprint` as deixa de fora, então saves antigos continuam válidos.
  - **`gdialog_barter`** marca `BarterRequest` na visão do nó. A tela de escambo não abre: o `InspectBarter` continua só nos mapas 4 e 5.
  - **A troca com a caixa** precisa ser `caixa↔self` com a caixa no MAP. Ela não move itens.
  - **Divergência conhecida:** no CE, depois da conversa, o inventário próprio do NPC vai para a caixa. Aqui ele fica com o NPC.
  - **`move_to`** só aceita o dude na própria elevação. O deslocamento é aplicado no commit.
  - **`load_map`** só aceita índice de mapa, uma vez por conversa. Grava o GVAR 27 e roda a transição quando a conversa termina (`ScriptTalkView.MapLoad`). Para `(14, 13)`, usa o `GrazingStart`.
  - **Roll de skill do NPC** usa o PRO: padrão + multiplicador × (estatística 1 + estatística 2) + pontos do PRO, sem críticos (política do projeto).
- **Godot ([ArroyoVillageQuestsPreview.cs](../../src/Preview/ArroyoVillageQuestsPreview.cs)):**
  - o pedido de escambo mostra um aviso de "Escambo indisponível";
  - o `load_map` ou o `move_to` reconstroem a cena como uma chegada (`FinishArrival`).
- **Vanilla:** as cópias não batem com o hash RPU, então esses NPCs ficam sem conversa (`NoScript`).

**Testes:**
- **`--self-test`:** 691 grupos. Os 6 novos de [KlamathTalkTests.cs](../../tools/TempleInspector/KlamathTalkTests.cs) cobrem:
  - os opcodes numéricos;
  - o pedido de escambo e sua limpeza;
  - objeto nulo;
  - `move_to` com save/load e recusa em outra elevação;
  - `load_map` com GVAR 27 e save/load, além das recusas;
  - a rodada de reabastecimento.
- **`--klamath-talk-report` (RPU, `KLAMATH_TALK_OK`):** percorre em largura até 400 caminhos (profundidade 7) de cada falante nos 7 mapas. São 10 instâncias: Maida, Sajag, Slim, 2 Duntons no Downtown e 2 na Grazing, e Torr em 3 mapas.
  - Nenhuma parada `Unsupported`.
  - Há pedidos de escambo nos 4 mercadores.
  - Os Duntons e o Torr chegam à Grazing em 17704, elevação 0, rotação 1, com GVAR 27 = 13 e save/load conferido.
  - O quarto do Sajag não é alcançado: uma sessão nova não tem os 20 caps. Ele é coberto no teste sintético de `move_to`.
- **`--klamath-talk-report` (Vanilla):** 0 programas auditados, todos `NoScript`.
- **`--klamath-test` (Godot, RPU, `KLA001_TALK_OK`):** depois da travessia, anda até o Torr, conversa pela janela (opções 0, 0, 0) e chega à Grazing em 17704.

**Bateria:** o `Validate-Temple.ps1` passa na RPU (33 passos, com o novo `klamath-talk` e o `godot-klamath` exigindo `KLA001_TALK_OK`) e no Vanilla (32 passos).

**Pontos fechados depois (21/11/2026, fato verificado):**
- **`game_time_hour`:** confirmado no CE (`scripts.cc`). O valor é `100 * ((t / 600) / 60 % 24) + (t / 600) % 60`, com `gGameTime` começando em 302400. A fórmula do motor foi aplicada literalmente.
- **Nomes:** o CE usa `critterGetName`, que procura no `scrname.msg` a linha 101 + o índice 0-based no `scripts.lst` e cai no nome do PRO só quando a linha falta ou está vazia.
  - `ScriptDialogueProfile.CritterName` faz o mesmo nas conversas, inclusive em Arroyo.
  - Na RPU aparecem Maida, Sajag, Slim, Dunton e Torr.
- **Caps de verdade:** o relatório agora tem uma sessão "financiada". O dude anda até os 2 contêineres sem script do Downtown, abrindo só portas destrancadas, e pega os caps deles (56 + 45 = 101). As explorações dos 4 falantes do Downtown repetem-se a partir dela.
- **Correção no roteamento de itens:** um item criado pelo script (`create_object`) agora pode ser entregue por qualquer criatura do MAP, mesmo sem inventário próprio no MAP.
  - Antes, a compra de uma bebida da Sajag lançava exceção no commit.
  - Item próprio do NPC continua exigindo o inventário do MAP.
  - O commit recusa sem aplicar nada (`CanGrantScriptItem`).
- **Segunda conversa:** a exploração emenda uma nova conversa com o mesmo falante quando a anterior termina, porque o `talk_p_proc` ramifica por "já se conheceram".
- **Busca guiada:** procura a opção estaticamente mais próxima de cada nó-alvo (arestas de opção e de chamada do INT), em até 3 conversas. Ela mostra que o quarto do Sajag e os nós de XP dependem de estado que uma sessão nova não tem:
  - **Quarto do Sajag:** o `Node016` só chama o `Node960`/`Node950` com reputação de Klamath (GVAR 48) > 5, ou com o traço/perk 39 e |GVAR 48| > 5.
  - **Sulik com a Maida (`node020`, 500 XP):** o `barter_for_sulik` exige `item_caps_total(dude)` > 349.
  - **Sajag `Node013` (100 XP) e Duntons `Node009` (150) / `Node902` (250):** não foram alcançados. Os portões exatos não foram lidos (inferência: estado de missão ou rolagem de Barter).
  - **Torr (200 XP):** está em `leave_player`, fora do `talk_p_proc`.

**Fatia 4b — reabastecimento das caixas e escambo de Klamath (pedido do usuário, 21/11/2026; fato verificado):**
- **[KlamathBoxRestock.cs](../../src/Runtime/KlamathBoxRestock.cs)** lê o `map_enter_p_proc` das 3 caixas RPU (hash fixado). Cada bloco `check_restock_item` tem o mesmo formato de 352 instruções; só variam PID, mínimo, máximo e chance.
  - **`kibbox` (Maida/Buckner):** 17 itens, período de 1.728.000 ticks (2 dias).
  - **`kisbox` (Sajag):** 14 itens, 2 dias.
  - **`kidbox` (Duntons):** 6 itens, 21 dias.
  - **No MAP as três caixas estão vazias.** Nenhum PID de estoque está entre os 53 PIDs de missão do `move_quest_items`.
- **Razão de itens ([ItemGrants.cs](../../src/Runtime/ItemGrants.cs), contrato estendido com autorização do usuário):** ganhou o estoque de caixa, com uma linha por caixa e PID (`AddBoxStock`/`TakeBoxStock`).
  - O `Contents(caixa)` inclui essas unidades, e o `PrototypeOf` as resolve.
  - O checkpoint guarda as linhas em `SavedScriptWorld.Stock`. O campo é opcional e fica ausente quando vazio, então saves antigos não mudam.
  - Linhas concedidas a partir de uma caixa verificada voltam no load.
  - Itens vendidos à caixa ficam como linhas de armazenamento, e o load aceita a caixa como destino (`KlamathBoxDestination`).
- **O reabastecimento roda no mundo ([WorldKlamathMerchants.cs](../../src/Runtime/WorldKlamathMerchants.cs)):** a cada chegada a um mapa de Klamath e no início da sessão, com os locais da própria caixa.
  - A primeira entrada grava LVAR 3 = 1, LVAR 0 = 0 e LVAR 1 = 1.
  - Quando LVAR 7 < `game_time`, roda uma rodada e grava LVAR 7 = `game_time` + período.
  - Sem os PROs dos itens (sessão sem `runtimePrototype`), a caixa espera.
  - O trancamento da caixa (LVAR 0) não é modelado.
- **Escambo ([WorldBarter.cs](../../src/Runtime/WorldBarter.cs)):** um mercador de Klamath auditado negocia só durante a própria conversa, que é quando o CE põe os bens da caixa nas mãos dele. O mercado junta o inventário do NPC e a caixa (`BarterStack.Owner`).
  - **Compra:** sai do estoque da caixa e vira uma concessão de item criado ao dude.
  - **Venda:** vai para a caixa.
  - **Revenda de um item comprado da caixa:** devolve a unidade ao estoque dela.
  - **Modificador:** com `gdialog_barter(mod)`, vale o modificador do script; pelo botão Barter, vale o da reação.
  - **Na janela Godot:** o pedido abre a tela de escambo depois que o nó termina.
- **`--klamath-talk-report` (RPU):**
  - **Início de sessão:** o reabastecimento dá 201 unidades à `kibbox`, 242 à `kisbox` e 117 à `kidbox`, todas dentro dos intervalos, com LVAR 7 = agora + período e save/load conferido.
  - **Maida, Sajag e Duntons:** a conversa guiada chega ao procedimento de escambo e o mercado mostra os bens da caixa (16, 13 e 6 linhas). A compra de um item com os caps da sessão financiada sai da caixa e passa no save/load; a revenda devolve a unidade.
  - **Slim:** o mercado abre só com o inventário dele, mas a sessão no Mall não tem caps.
- **`--klamath-test` (Godot, RPU, `KLA001_BARTER_OK`):** abre as portas destrancadas no caminho, conversa com a Maida pela janela (`Node007` → `maida_barter`) e confirma que a tela de escambo abriu com os bens da caixa.

**Divergências fechadas (pedido do usuário, 21/11/2026; fato verificado):**
- **Inventário próprio do NPC → caixa:** o `talk_p_proc` termina com `move_obj_inven_to_obj(self_obj, caixa)`, e no commit da conversa o inventário do MAP do mercador passa a ficar na caixa (`MoveInventoryToBox`).
  - O NPC fica vazio, inclusive sem a arma na mão, como no `itemMoveAll` do CE.
  - Esses itens aparecem no mercado vindos da caixa, e a compra continua sendo concessão do próprio NPC.
  - O checkpoint guarda a lista em `SavedScriptWorld.MovedInventories` (campo opcional).
  - RPU: a Sajag tem 2 unidades próprias, e a caixa dela vai de 271 para 273 depois de uma conversa completa.
- **Caixa → corpo (`destroy_p_proc`):** a regra é derivada do registro de morte. Um mercador de Klamath morto mostra no corpo o próprio inventário mais tudo da caixa: estoque, bens vendidos e inventário movido. A caixa fica vazia.
  - Os mercadores ficam registrados como corpos possíveis no razão, mesmo sem inventário no MAP.
  - Pegar um item de estoque do corpo vira concessão de item criado a partir da caixa.
  - RPU, com a Sajag marcada como morta por `DebugDefeat` (uso de auditoria): o corpo tem 273 unidades, a caixa 0, e o saque de 1 unidade funciona.
  - **Limite verificado:** o checkpoint de combate só guarda mortes de criaturas de encontro do MAP, e Klamath não tem combate (o COM-004 é o do Templo). Por isso um mercador ainda não morre em jogo, e a morte dele não é salva. A regra está pronta para quando houver combate em Klamath.
- **Correção no load:** carregar um save repetia o reabastecimento que o construtor já tinha feito, somando estoque. Agora o `ResetScriptWorld` limpa o estoque das caixas e os inventários movidos antes do restore, e o `Reset()` roda o reabastecimento de novo.

**Pendências fechadas (pedido do usuário, 22/11/2026, depois da integração 71e2025):**
- **Trancamento da caixa — não se aplica ao jogador (fato verificado, RPU):** as três caixas (`kibbox` 15349, `kisbox` 15951, `kidbox` 14747) ficam fora da área jogável, numa faixa além da borda do mapa. A partir da entrada do dude, com todas as portas abertas e sem contar as criaturas, nenhum dos 6 vizinhos de nenhuma delas é alcançável, entre os 9675 hexes da cidade.
  - O LVAR 0 (tranca), o `use_p_proc` e o arrombamento do script da caixa nunca encontram o jogador.
  - Os bens só saem pelo escambo ou pelo corpo do mercador. O razão continua respondendo `ScriptRequired` para a caixa, o que é fiel.
  - O código também segue o modelo de porta: Lockpick −20, 45 XP uma vez (LVAR 5) e emperra numa falha crítica. Ele chegou a ser escrito, mas foi descartado por não ter caminho de jogo.
- **Sobra destruída no reabastecimento:** quando o alvo sorteado fica abaixo do que a caixa tem, o excesso sai de qualquer unidade daquele PID. O CE empilha itens idênticos, então quais unidades saem é invisível. A ordem usada aqui é:
  - primeiro as unidades do próprio reabastecimento;
  - depois as que o jogador vendeu ali. A linha guardada sai do razão como tomada por script (`TakeForScript`), e o checkpoint não muda de formato;
  - por último os bens próprios do mercador que uma conversa moveu para lá. RPU: os PIDs 29 e 299 da Sajag estão na lista do `kisbox`. Ficam num registro novo, `SavedScriptWorld.Destroyed` (opcional), descontado do mercado, do corpo e das concessões.
  - Uma caixa cujo mercador morreu não é reabastecida: os bens estão no corpo.
  - **Relatório (RPU):** o dude compra 5 unidades do PID 284 do Dunton por 76 caps e vende à Maida. Depois de 2 dias, reentra no Downtown com todo `random()` no mínimo. A caixa do Buckner fica com 2 (as 4 próprias e 3 das vendidas destruídas). A caixa da Sajag, depois de uma conversa, vai de 5 unidades de 29/299 para 0. O save/load mantém tudo, e o corpo da Sajag não traz de volta o que foi destruído.
- **Morte do mercador salvável — continua bloqueada:** depende de combate em Klamath. Hoje nenhum caminho de jogo fere um mercador: a luta só começa com criaturas de encontro ou hostis por script, e os mercadores de Klamath não são nenhum dos dois. Aceitar no checkpoint uma morte que o jogo não produz enfraqueceria a validação. Fica para a fatia de hostilidade e combate de Klamath.

**Desconhecido / próximas fatias:**
- **4b:** rodar o `map_enter_p_proc` das caixas (reabastecimento, arrays sfall, `create_object`, `critter_inven_obj`). Só então abrir o escambo de Klamath com o estoque real, mover o inventário próprio do NPC para a caixa e lidar com o `destroy_p_proc` (caixa → corpo).
- **Os outros procedimentos** desses scripts (`critter_p_proc`, `timed_event_p_proc`, `map_enter_p_proc`) continuam sem rodar.
- **XP de missão:** os portões dos nós de XP listados acima ainda não foram lidos.

## 9. Fatia 5 — furto, combate e saque dos mercadores (22/11/2026)

Os cinco INT da RPU estão identificados por tamanho e SHA-256 em [KlamathMerchants.cs](../../src/Runtime/KlamathMerchants.cs).
Os pares abaixo são offset de início no INT e contagem de instruções do procedimento. Para reproduzir a leitura, use
`TempleInspector --data-dir <RPU> --script scripts/<nome>.int --instructions`.

| INT | `critter_p_proc` | `pickup_p_proc` | `combat_p_proc` | `damage_p_proc` | `destroy_p_proc` |
|---|---:|---:|---:|---:|---:|
| `kcmaida` | 3434 / 33 | 3552 / 19 | 8178 / 36 | 8298 / 22 | 6244 / 448 |
| `kcsajag` | 2652 / 33 | 2770 / 19 | 7470 / 31 | 7572 / 22 | 5536 / 448 |
| `kcdunton` | 4750 / 172 | 5626 / 19 | 11250 / 37 | 11196 / 19 | 9230 / 456 |
| `kcslim` | 2542 / 33 | 2660 / 19 | — | 7112 / 22 | 5190 / 444 |
| `kctorr` | 2500 / 160 | 3112 / 19 | — | 8144 / 27 | 6148 / 461 |

- **Furto e ataque.** `BeginSteal` usa o procedimento vazio `use_skill_on_p_proc` e abre o inventário que o NPC tem consigo. Depois de uma conversa que moveu seus bens para a caixa, eles ficam fora da janela de furto. Se o jogador é flagrado roubando ou plantando um item, `EndSteal` executa o `pickup_p_proc`, como `inventoryOpenStealing` no CE. Maida, Sajag, Slim e Torr gravam LVAR 5 = 2. Ao enxergar o jogador, passam LVAR 5 para 1 e atacam. Os Duntons gravam GVAR 204 = 1, que os dois leem e mantêm. Cada Dunton ainda precisa enxergar o jogador para iniciar o ataque. [WorldSkillScripts.cs](../../src/Runtime/WorldSkillScripts.cs), [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs).
- **Armas e dano.** No início de um turno ativo, Maida provisiona a faca (PID 4, variável privada 8, `fixed_param == 4`), Sajag provisiona o porrete (PID 5, variável privada 7) e cada Dunton pode provisionar a soqueira com espinhos (PID 234) uma vez, com LVAR 11 = 0. Todos checam se já carregam o PID. Os INT criam e adicionam o item ao inventário. O CE equipa pela IA. Slim e Torr usam o equipamento que já têm. O interpretador executa `damage_p_proc` na fonte jogador, inclusive no golpe letal. Maida, Sajag e Slim marcam LVAR 6 e GVAR 68. Dunton marca GVAR 204. Torr marca GVAR 203 e, no Downtown, GVAR 68. [WorldKlamathMerchants.cs](../../src/Runtime/WorldKlamathMerchants.cs), [WorldCombat.cs](../../src/Runtime/WorldCombat.cs).
- **Morte e globais.** O interpretador executa o `destroy_p_proc` com a distinção entre fonte jogador e outras fontes. Na morte causada pelo jogador, Maida, Sajag, Slim e Torr acrescentam 1 a GVAR 5, tiram 10 de karma e 5 da reputação local (GVAR 48). Dunton acrescenta 1 a GVAR 4, soma 5 de karma e 2 de reputação. O bytecode aplica também Champion, Berserker e Childkiller conforme os limiares e o tipo de criatura de `metarule(51, self_obj)`. Atualiza a faixa de karma em GVAR 37–45, com o perk Karma Beacon (95) dobrando o karma usado para escolher a faixa. Dunton grava GVAR 188 = 1 com qualquer fonte. Torr grava GVAR 70 = 1, 75 = 1, 102 = 3 e, no Downtown, 68 = 1 com qualquer fonte. [IntDialogueMachine.cs](../../src/Runtime/IntDialogueMachine.cs), [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs).
  - Com GVAR 4 + 5 ≥ 25, Champion testa GVAR 4 > 3 × GVAR 5 ou Champion já ativo, com GVAR 1 = 0. Berserker testa GVAR 5 > 2 × GVAR 4 ou Berserker já ativo. Cada reputação limpa a outra. Tipo 2 incrementa GVAR 1, limpa Champion e aplica −15 de karma e −8 de reputação além do ajuste normal.
  - As faixas 37–44 selecionam, em ordem, karma efetivo ≥ 1000, ≥ 750, ≥ 500, ≥ 250, > −250, > −500, > −750 e > −1000. Fora dessas faixas, seleciona GVAR 45.
- **Corpo e checkpoint.** O `move_obj_inven_to_obj(caixa, self)` da morte entrega a caixa ao primeiro cadáver na ordem de mortes do combate. Isso dá um único destino à caixa compartilhada pelos Duntons no Downtown. O corpo inclui o estoque restante, os bens próprios enviados à caixa, as vendas e a arma que o próprio morto ainda carregava. O saque usa a contabilidade existente de itens e peso. O v14 guarda corpos, XP, GVARs e LVARs nos registros existentes. Os campos opcionais `MerchantWeapons` e `MerchantBoxRecipients` em `SavedScriptWorld` só aparecem quando há armas geradas ainda com os NPCs ou uma transferência de caixa. O restore resolve cada registro contra o NPC auditado, o PRO e o cadáver que recebeu a caixa. Saves anteriores sem mortes de mercador continuam legíveis. [ItemGrants.cs](../../src/Runtime/ItemGrants.cs), [WorldKlamathMerchants.cs](../../src/Runtime/WorldKlamathMerchants.cs).

**Limites em relação ao CE.** A IA do remake equipa diretamente a arma provisionada, enquanto o CE escolhe e equipa a arma
durante a decisão da IA. A entrada no encontro automático mantém o requisito do remake de um caminho até o jogador.
Os ramos de movimento e timers de missão permanecem fora da fatia. Isso inclui os gatilhos alternativos de hostilidade do
`kcdunton` (VAR privada 10 e MVAR 17, fala 600 no Downtown) e do `kctorr` (MVAR 18, `Node915` e GVAR 182).
Itens plantados com sucesso continuam vinculados ao NPC depois de uma conversa. No CE eles acompanham o restante do inventário
quando `itemMoveAll` o envia à caixa. Fora da luta, o remake também não retém o `whoHitMe` anterior para uma morte por
explosivo temporizado.
O relatório cobre o Torr do Downtown e do Canyon. O Torr em 24572 na Grazing ficou fora do ensaio por falta de rota a partir
da entrada 17704 com as portas disponíveis. No Vanilla, os cinco INT são diferentes e as regras desta fatia não se ativam.

**Verificação.** [KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs) percorre o furto pela Skilldex,
turnos de IA e ataques do jogador, morte, custódia da caixa, saque e restauração com dados RPU. Passaram nove encontros do
MAP e dois cenários com Sajag após uma conversa, incluindo o reabastecimento que destruiu sobras. O relatório fez 40
save/loads e confirmou o saque das armas geradas pelos três scripts de turno. `--klamath-test` no Godot headless confirma a
janela de furto e o início de combate com Sajag armada (`KLA001_STEAL_COMBAT_OK`).
O `--self-test` passou nos 715 grupos antes e depois. O `Validate-Temple.ps1` headless, com timeout de 600 segundos por
etapa, passou nas 35 etapas da RPU e nas 34 do Vanilla.

## 10. Fatia 6 — recrutamento de Sulik em Downtown

- **Pagamento à Maida.** Na RPU, `barter_for_sulik` (offset 8640, 35 instruções) exige mais de 349 caps, retira 350 e chama
  `node020` (19708). Esse nó marca LVAR 11 = 1 e GVAR 235 = 1, dá 500 XP e aumenta GVAR 48 em 10. Com saldo insuficiente,
  a resposta muda a reação da Maida. O recrutamento só ocorre ao conversar com Sulik depois da quitação.
- **Sulik.** O INT RPU de 58.142 bytes e o objeto original de Downtown (PID `0x01000061`, SID `0x04000023`,
  offset MAP 334724) são verificados por [WorldKlamathSulik.cs](../../src/Runtime/WorldKlamathSulik.cs). A conversa consulta
  a presença de Sulik e a capacidade do grupo no bytecode. `Node052` marca GVAR 716 quando a entrada é oferecida.
  `Node800` (41468) limpa LVAR 11, inicializa LVAR 12 em 6, guarda o time anterior em LVAR 13 e chama `party_add(self)`
  depois de pôr o time em 0. A entrada é aplicada ao terminar a conversa, junto aos demais efeitos preparados pelo INT.
- **Bolsa e checkpoint.** O CMP-001 passa a reconhecer a identidade original de Sulik. O martelo (PID 6) e a jaqueta
  (PID 74) do MAP entram na custódia da bolsa, com a mesma origem que já tinham. O v14 usa `Companions`, `Stored`
  e os campos de script existentes. A restauração exige o INT RPU, a identidade do MAP, a quitação e os locais de
  recrutamento. A impressão digital anterior continua aceita para checkpoints feitos antes desta fatia.
- **Ensaio RPU.** O `--klamath-talk-report` usa 152 caps da Anciã, 109 de recipientes das Rat Caves e 101 de Downtown.
  O ensaio monta as chegadas para recolher essas fontes. Ele compara o caso de 101 caps com o pagamento de 350 dos
  362 reunidos e recarrega a partida entre o pagamento e o recrutamento. A bolsa recebe a lança do jogador, que pode
  retirá-la depois do load. [KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

**Limites em relação ao CE.** O grupo e a bolsa de Sulik são acessíveis em Downtown. Seguir o jogador na exploração,
atravessar mapas como seguidor, esperar e voltar ao grupo ficam para outra fatia. O caminho pago à Maida é o caminho
verificado ponta a ponta. O INT também contém pagamento direto a Sulik em `Node915`, quitação pela Maida pelo resgate de
Torr e retorno ao grupo em `Node1100`. Esses caminhos não foram validados nesta fatia.

**Verificação.** O `--self-test` passou nos 715 grupos antes e depois. O `--klamath-talk-report` passou na RPU
(`SULIK_RECRUITMENT_OK`) e no Vanilla. Em headless, `--klamath-test` abriu a bolsa de Sulik com seu equipamento original
depois das duas conversas (`KLA001_SULIK_OK`), com 350 caps fornecidos à sessão de QA. O teste focado
`--companion-inventory-test` também passou na RPU.

## 11. Fatia 7 — Sulik acompanha o jogador entre Downtown e Mall

- **Seguimento no INT RPU.** O `critter_p_proc` de `kcsulik.int` (offset 11656) consulta LVAR 11 e GVAR 398 antes de seguir.
  A caminhada começa quando a distância passa de 1,5 × LVAR 12 e vira corrida acima de 3 × LVAR 12. Com o valor inicial 6,
  os limiares são 9 e 18 hexes. O remake procura um destino alcançável no anel em torno do jogador. Tenta posições mais
  próximas quando uma parede ou uma porta corta o caminho. A posição é aplicada no runtime e a cena reproduz o trajeto.
  [WorldKlamathSulik.cs](../../src/Runtime/WorldKlamathSulik.cs)
- **Travessia.** No CE, `partyMemberRecoverLoad` restaura o mesmo membro do grupo e `_partyMemberSyncPosition` o posiciona
  em torno do jogador antes de `map_enter_p_proc` (`party_member.cc` e `map.cc`, revisão `e97087b`). Sulik não tem
  `map_exit_p_proc`. O `map_update_p_proc` (22432) trata consumíveis durante exploração. No remake, Sulik chega junto ao
  jogador pelo exit grid Downtown ↔ Mall. A direção preferida é a rotação do jogador mais 4, como o primeiro membro no CE.
  A cena do Mall usa uma projeção do objeto original de Downtown. A volta descarta essa projeção e usa a mesma chave no
  mapa de origem, sem recriar o NPC nem a bolsa. [WorldSession.cs](../../src/Runtime/WorldSession.cs)
- **Checkpoint.** O campo opcional `Companions[].Position` do v14 registra o mapa, a elevação, o hex e a rotação atuais
  de Sulik. O campo `Map` do registro continua identificando Downtown para autenticar os dados e vincular a custódia dos
  itens. Ferimentos e condições seguem no bloco de combate. Os saves da fatia 6 continuam começando com Sulik em
  Downtown. O restore recusa trocar a origem ou apontar a posição para um mapa fora da rota verificada.
  [WorldCompanionCheckpoint.cs](../../src/Runtime/WorldCompanionCheckpoint.cs)

**Limites em relação ao CE.** A fatia cobre a exploração e a passagem entre Downtown e Mall. O jogo original também
transporta o grupo por outras áreas, escolhe um desvio aleatório perto do ponto de seguimento e tem rotinas próprias para
espera e abandono. O uso de consumíveis entrou em 01/12/2026 (`map_update_p_proc` e `Node1001`, ver a auditoria de IA). Aqui o desvio é determinístico, a posição de chegada é escolhida entre os vizinhos
livres, e Sulik permanece no mapa em que estava quando o jogador sai do trecho coberto.

**Verificação RPU.** O relatório percorreu as duas saídas originais, andou com Sulik no Mall e recarregou lá antes da volta.
A mesma chave de Sulik, o martelo equipado, a jaqueta e a lança recebida do jogador sobreviveram à ida e volta. Dois
ensaios controlados usaram a rotina de dano em combates manuais. Sulik ficou com 77 HP em Downtown, baixou a 69 HP no
Mall e voltou com 69 HP após o load. O Godot headless desenhou uma só instância em cada chegada e abriu a mesma bolsa
no Mall (`KLA001_SULIK_TRAVEL_OK`). [KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs),
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

Os 715 grupos do `--self-test` passaram antes e depois. Os relatórios de travessia e diálogo passaram na RPU e no Vanilla.
Na RPU, `--companion-inventory-test` e `--prologue-test` também passaram em headless.

## 12. Fatia 8 — Sulik espera e volta a seguir

- **Ordem de espera.** No INT RPU, `Node1000` oferece o texto genérico 14:10002. `Node1002` (offset 44494)
  grava `game_time` em LVAR 11 e executa `party_remove(self)`. No CE, a remoção tira Sulik do grupo e preserva o mesmo
  objeto no lugar. No remake, LVAR 11 exclui Sulik do grupo ativo, da seleção da bolsa e do combate. Sua posição,
  inventário, arma e ferimentos continuam ligados ao mesmo registro. [WorldKlamathSulik.cs](../../src/Runtime/WorldKlamathSulik.cs)
- **Retorno ao grupo.** Com LVAR 11 preenchida, o diálogo oferece o texto 14:10100, que chama `Node1100` (50980).
  Ele verifica Carisma, limite de companheiros e reputação de Klamath. No caminho aceito, limpa LVAR 11, repõe o time 0
  e executa `party_add(self)`. No caminho de reputação insuficiente, a recusa preserva a espera. O interpretador
  lê os locais do script em Downtown e o contexto de jogo no mapa atual, inclusive quando o interlocutor está no Mall.
  [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)
- **Checkpoint.** A espera usa a LVAR 11 já salva pelo v14. A posição permanece em `Companions[].Position` e a
  custódia fica vinculada a Downtown. Com a espera ativa, o exit grid leva só o jogador. A fala de retorno usa o
  registro que já existe, com os itens, o equipamento e os ferimentos anteriores.

O roteiro comum de espera em Downtown e Mall não compara o tempo atual ao horário salvo em LVAR 11. A rotina da
tribo usa outras variáveis e temporizadores. Essa rotina e as saídas do grupo por hostilidade ficam fora desta fatia.

**Verificação.** O relatório RPU preservou Sulik no hex 27090 do Mall, com 69 HP, a arma equipada e os mesmos itens,
enquanto o jogador caminhou, entrou em combate sem ele, saiu para Downtown e recarregou lá. Na volta, `Node1100`
retomou o seguimento sem cobrar caps ou conceder XP. Um ensaio separado confirmou a recusa com GVAR 48 = −15.
O Godot headless confirmou as duas opções de diálogo, a permanência no Mall e a nova travessia
(`KLA001_SULIK_WAIT_OK`). Os 715 grupos sintéticos passaram antes e depois. O relatório de Klamath passou na RPU e
no Vanilla, e a bolsa de companheiros passou em headless na RPU.

## 13. Fatia 9 — Torr e a proteção dos brâmanes

- `kctorr.int` `Node020` (14296) grava GVAR 182 = 1, avança 9.000 ticks e chama `load_map(14, 13)`. O `map_enter_p_proc`
  de `klagraz.int` (384) usa o hex 17704 e limpa GVAR 27. `kctorr.int` `set_critter` (8986) põe Torr no hex 17701,
  rotação 3, e ativa a avaliação da missão em MVAR 4. A cena e a navegação usam essa posição do mesmo objeto original.
  [WorldKlamathGrazing.cs](../../src/Runtime/WorldKlamathGrazing.cs)
- A entrada registra os sete escorpiões de `kcscorp.int` e `kcscorpa.int` em MVAR 19. Os ataques começam por percepção
  e as mortes em combate avançam MVAR 5. Os quatro brâmanes de `kcbrahmn.int` entram passivos e podem morrer em combate.
  A morte aumenta GVAR 74. Quando o jogador os mata, `destroy_p_proc` (766) também escreve GVAR 76 e MVAR 18.
  [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)
- Os 48 exit grids originais retornam a Downtown no hex 19850. `klagraz.int` `map_exit_p_proc` (2180) avalia a missão
  ativa na travessia. Com o contador completo e os bloqueios do script limpos, o resultado é GVAR 182 = 2, +250 XP,
  +3 de reputação em Klamath e +50 de karma com recálculo de GVAR 37–45. A saída incompleta escreve GVAR 182 = 3.
  Os estados finais impedem que uma segunda saída pague a recompensa novamente.
- O checkpoint v14 já guarda os corpos, as variáveis e o XP. A restauração compara MVAR 5 aos corpos dos escorpiões
  verificados. Um save anterior carregado dentro da Grazing recupera o contador desses corpos sem executar a saída.

**Fonte.** `maps/klagraz.map` (`FA1068AE…8728B4`), `klagraz.int` (`1AA8B101…1DB402`), `kcscorp.int`
(`EF6EDF94…0380D`), `kcscorpa.int` (`F1F8F136…9DD1`) e `kcbrahmn.int` (`1EC9A3A4…773E4`) de `mods/rpu.dat`.
Os dois scripts dos escorpiões apontam seus ataques para o jogador. O posicionamento e as condições de saída foram
verificados no bytecode RPU. As equipes e a rotação seguem as operações correspondentes do CE.

**Diferenças para o CE.** A simulação usa a detecção e a navegação de combate já integradas no remake. A rotina sazonal
de iluminação continua pendente; o deslocamento dos escorpiões e a cauda no cadáver entraram na fatia 33 (seção 38).
O roteiro alternativo de roubo de gado entrou nas fatias 10 e 25. Nenhum script de Klamath grava o GVAR 188 (seção 38).

**Verificação.** Na RPU, `--klamath-talk-report` percorreu `Node006 → Node007 → Node020` e cinco combates iniciados pelos
escorpiões. As sete mortes renderam 420 XP de combate. A volta a Downtown somou 250 XP de missão uma vez. O relatório
recarregou após a chegada, durante o progresso e após a volta. Em ensaios separados, a saída antecipada e a morte de um
brâmane em combate terminaram sem recompensa. O corpo e os efeitos da morte do brâmane sobreviveram ao save/load.
`--klamath-test` confirmou Torr na posição roteirizada e a saída original em Godot headless (`KLA001_GRAZING_EXIT_OK`).
Os 715 grupos sintéticos passaram antes e depois e o relatório de Klamath também passou no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 14. Fatia 10 — roubo de gado dos Duntons

- O `Node975` de `kcdunton.int` (25358) grava GVAR 102 = 1 e GVAR 179 = 1. A oferta em Downtown avança 9.000 ticks
  antes de `load_map(14, 13)`. A saída original de Grazing antes de distrair Torr grava GVAR 76 = 1 e GVAR 102 = 3.
- Em Grazing, o `Node018` de `kctorr.int` (14226) exibe a mensagem 300. Ao avançar, `Node930` (10514) registra
  o roubo (GVAR 102 = 2 e GVAR 77 = 1), o desaparecimento de Torr (GVAR 71 = 1), a partida dos Duntons
  (GVAR 184 = 1) e a falha da guarda (GVAR 182 = 3). O diálogo reduz o karma em 10 e a reputação de Klamath em 8.
- `scampera` (10216) agenda o evento de parâmetro 3 após 10 ticks. `scamperb` (10260) tenta correr para um hex
  12 passos adiante na direção 3 e agenda o evento 4 após mais 10 ticks. `scamperc` (10348) esconde Torr e zera
  MVAR 4. A partir daí, o exit grid preserva GVAR 102 = 2. O descarregamento do mapa cancela os eventos pendentes,
  como `EVENT_TYPE_SCRIPT` na fila do CE. [WorldKlamathGrazing.cs](../../src/Runtime/WorldKlamathGrazing.cs)
- Ao entrar em Downtown, `kladwtwn.int` (ramo 9738, SHA-256 `5A27DC45…168835C`, 11.982 bytes em `mods/rpu.dat`)
  muda GVAR 77 de 1 para 2. `Node008 → Node985 → Node009` paga 50 caps, cinco carnes secas (PID 284) e 150 XP, reduz
  o karma em mais 60 e grava GVAR 181 = 1, que ambos os Duntons leem para evitar novo pagamento.
- O campo opcional `TorrTimer` do checkpoint v14 guarda o próximo parâmetro e o tick de disparo. O restore valida
  a pendência contra o mapa, Torr vivo e o estado da distração. As globais, itens e XP usam os registros v14 existentes.
  [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)

**Diferenças para o CE.** O caminho coberto cobra em Downtown. A aparição dos brâmanes roubados no curral de Downtown
e a cobrança alternativa em Grazing foram feitas na fatia 25 (seção 30). Nocautear o Torr não existe no bytecode RPU
(seção 30). A fuga reutiliza o movimento animado do remake. O fade de tela durante a fuga permanece pendente.

**Verificação.** `--klamath-talk-report` percorreu a aceitação e o blefe após um combate normal. O relatório recarregou
antes de cada evento, verificou a corrida do hex 17701 ao 18913 e o sumiço após 20 ticks, voltou pela saída original e
recebeu a recompensa. Depois do load, conversar com os dois irmãos preservou o mesmo saldo. Um ensaio separado saiu
cedo, registrou falha e recarregou sem cobrar. O relatório também passou no Vanilla. Os 715 grupos do self-test passaram
antes e depois. O Godot headless na RPU abriu a porta original no hex 19100, executou a oferta, exibiu o blefe e removeu
Torr e seu colisor no segundo evento, antes de voltar por terra para receber o pagamento (`KLA001_DUNTON_RUSTLING_OK`).
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 15. Correções antes da fatia 11 — retorno e IA dos mercadores

- A entrada em Downtown pelo mapa-múndi executa o mesmo `RunKlamathRestock` das transições locais. O ensaio de sobra
  usa a saída original, avança o relógio até o prazo vencer e volta pela entrada de Klamath no mapa-múndi. Ele verifica
  a atualização do prazo, os bens que sobram e o save/load. O combate posterior confirma que as sobras destruídas
  continuam ausentes no cadáver. [WorldMapTravel.cs](../../src/Runtime/WorldMapTravel.cs)
- Os `map_enter_p_proc` dos cinco INT fixados escrevem o traço 6 para equipe e o 5 para pacote de IA, como no CE.
  Equipe/pacote são 43/17 para Maida, 50/13 para Sajag, 50/126 para os Duntons, 43/24 para Slim e 43/34 para Torr.
  Na Grazing, as equipes dos Duntons e de Torr são 35 e 2, respectivamente. Uma tabela fornece as regras dos mercadores
  em todos os mapas, com armas e gatilhos de hostilidade preservados. O relatório confere os valores no combatente real.
  [KlamathMerchants.cs](../../src/Runtime/KlamathMerchants.cs) [KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

**Verificação.** O relatório RPU confirmou a volta a Downtown no hex 25075 e o reabastecimento dos dois estoques
vencidos. Os cinco pares foram conferidos nos combates do relatório. O self-test passou nos 715 grupos antes e depois.
O `Validate-Temple.ps1` passou em headless com 600 segundos por etapa, 35/35 na RPU e 34/34 no Vanilla.

## 16. Fatia 11 — acesso às Toxic Caves com Ardin

- O diálogo usa o `kcardin.int` do `mods/rpu.dat`, 21.240 bytes, SHA-256
  `65AD38CC927AC08617992D65E50C9066B22D25097ACB9F8C6BB49C7837441668`. Em Downtown, Ardin tem
  PID `0x0100003B`, SID `0x04000015` e 15 variáveis locais declaradas no índice 76 de `scripts.lst`.
  A conversa passa por `Node008 → Node023 → Node024 → Node025`. A opção normal de MSG 77:341 e a de
  Inteligência baixa 77:2003 chegam a `Node025`, no offset 12708. O opcode em 12728 executa
  `mark_area_known(0, 23, 1)` antes da resposta. Esse nó revela o local sem conceder XP.
  [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)
- No `city.txt` da RPU, a área 23 começa `Off`, em `(330, 107)`, com uma entrada `On` para
  `Klamath Toxic Caves` e `townmap_art_idx=-1`. Depois da conversa, o local aparece no mapa-múndi.
  Ao chegar e selecionar o local, a entrada direta usa o cabeçalho de `klatoxcv.map` (mapa 12,
  hex 20100, elevação 0, rotação 0). A saída acessível a pé abre o mapa-múndi na área 23.
  A marcha de retorno chega à entrada de Downtown, no hex 25075.
  [WorldMapTravel.cs](../../src/Runtime/WorldMapTravel.cs) [WorldMapWindow.cs](../../src/Preview/WorldMapWindow.cs)
- O checkpoint v14 guarda o local descoberto em `SavedScriptWorld.KnownAreas`, a visita em `EnteredMaps`
  e a marcha em `SavedWorldMap`. A assinatura do perfil de diálogo anterior a Ardin continua aceita.
  [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs) [KlamathTests.cs](../../tools/TempleInspector/KlamathTests.cs)

**Diferenças para o CE.** A descoberta é gravada ao concluir a conversa, conforme a transação de diálogo do
remake. O CE aplica o opcode ao executar o nó. A interface usa a posição de `city.txt` como centro do
marcador e o raio de seleção do remake. O CE calcula posição e seleção a partir do sprite de área.
A revelação reutiliza os quadrantes binários do mapa-múndi, sem a gradação e o alcance de Scout do CE.
O resgate de Smiley foi integrado na fatia 12. Os demais scripts das cavernas continuam pendentes.

**Verificação.** O `--klamath-travel-report` da RPU tentou entrar antes da conversa, caminhou até Ardin
com a porta original, concluiu o diálogo e restaurou a descoberta antes da primeira ida. Recarregou as
marchas de ida e volta, o interior da caverna e o mapa-múndi aberto pelo marcador `-2` no hex 17744.
Os três marcadores de destino 0 foram inspecionados separadamente e ficam fora do caminho a pé
verificado. O relatório passou no Vanilla, onde Ardin permanece fora do perfil de diálogo. O Godot
headless da RPU percorreu a conversa e a ida e volta pela interface (`KLA001_TOXIC_CAVES_OK`).
O `--prl04-test` headless passou na RPU e no Vanilla, incluindo a rota Arroyo–Klamath e o load durante a marcha.
O self-test passou com 715 grupos na base e 716 após a mudança, incluindo a restauração de um checkpoint anterior a Ardin.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 17. Fatia 12 — resgate de Smiley

- A RPU vincula `kcsmiley.int` ao PID `0x0100005F`, SID `0x04000002`, no hex 18651 da elevação 1 de
  `klatoxcv.map`. O INT tem 12.060 bytes, SHA-256 `7A2A45D3D91CEE9DB59DAACC3C84384B5F284301B06BD706BC48A6DA514F75FF`,
  e declara 18 locais no índice 82 de `scripts.lst`. A entrada fica na escada 20879/e0 e a subida na escada 15148/e1.
  O diálogo normal passa por `Node005 → Node007 → Node008 → Node009 → Node970`. O último nó grava LVAR 10 = 1.
  O remake usa a ordem original de mudar a equipe para 0 como gatilho da escolta temporária.
  [WorldKlamathSmiley.cs](../../src/Runtime/WorldKlamathSmiley.cs) [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)
- Smiley corre ao se distanciar mais de cinco hexes e procura um hex vizinho do jogador ao trocar de elevação.
  Quando o próprio Smiley chega a menos de sete hexes de 18335/e0, `leave_player` (7868) grava GVAR 197 = 2,
  encerra a escolta e concede 1.000 XP, 75 de karma e 8 de reputação. O NPC fica no ponto final até a saída do mapa.
  Chegar sozinho ao marcador do mapa-múndi não concede a recompensa.
  [WorldKlamathSmiley.cs](../../src/Runtime/WorldKlamathSmiley.cs)
- `kladwtwn.int` (ramo 9564–9738, SHA-256 `5A27DC451C7AA62E6F295E579472BD4ADB951C16E5A912B085E912B8E168835C`)
  muda GVAR 197 de 2 para 3 ao entrar em Downtown. A nova instância de Smiley fica no hex 23686/e0, com locais próprios.
  Ardin reconhece o resgate em `Node52b` quando o jogador aceitou as buscas antes de partir. Os 300 XP do script de
  Ardin vêm da entrega do molerat. A opção `Node014` da conversa de Smiley em Downtown ensina Gecko Skinning.
  O checkpoint v14 guarda a posição da escolta e o ensinamento em campos opcionais. A descoberta, o estado da missão,
  o karma, a reputação, o XP e os locais de ambas as instâncias usam o registro de script que já existia.
  [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs) [WorldMapTravel.cs](../../src/Runtime/WorldMapTravel.cs)

**Diferenças para o CE.** O remake atualiza a escolta ao caminhar e trocar de elevação. O CE roda o
`critter_p_proc` periodicamente. A busca por um hex vizinho tem alternativas quando o sorteio cai sobre
um bloqueio ou sobre a rota a pé do jogador. Os geckos nativos, o combate de Smiley e o Sentry Bot continuam
pendentes. O perk aprendido usa os efeitos de Gecko Skinning já integrados, que hoje cobrem os geckos de Arroyo.

**Verificação.** O `--klamath-travel-report` na RPU percorreu as duas escadas e a porta 18252/e1,
salvou e recarregou a escolta em ambas as elevações, concluiu o resgate no setor correto e voltou a Downtown
pelas saídas originais. O relatório também verificou o retorno a Ardin, o ensinamento único de Gecko Skinning
e a persistência da recompensa. O relatório de viagem passou no Vanilla, e o self-test passou com 716 grupos antes e
depois. O Godot headless na RPU percorreu o diálogo, a escolta entre elevações e o retorno a Downtown
(`KLA001_SMILEY_ESCORT_OK`). No Vanilla, o `--prl04-test` headless confirmou a rota Arroyo–Klamath com
save/load durante a marcha.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 18. Fatia 13 — Keeng Ra’at e a rota de combate das Rat Caves

- A RPU vincula o Keeng Ra’at ao PID `0x01000135`, SID `0x04000029`, offset 487372,
  no hex 25486/e2 de `klaratcv.map`. O `kcratgod.int` tem 2.108 bytes e SHA-256
  `F33B642F4976C5BF1212B8A8DA86E56E78443C7554233B1E85AFE05C0021CF65`. O `map_enter_p_proc` fixa
  equipe 3 e pacote 146. Os 16 ratos do Mall e os 42 roedores vinculados ao `zclrat.int` nas Rat Caves
  usam equipe 3 e pacote 7. Os encontros usam os vínculos originais dos dois mapas RPU e a percepção do combate.
  [WorldKlamathRats.cs](../../src/Runtime/WorldKlamathRats.cs)
- Slim oferece a missão no Mall. A rota de diálogo `Node008 → Node023 → Node024 → Node24a → Node920`
  põe GVAR 390 em 1 e entrega a chave original PID 298. O bueiro 10690 leva a 16948/e0 e a
  escada 20090 leva a 18912/e2. Na volta, as escadas 18712 e 16748 deixam o jogador no Mall, de onde
  a saída original retorna a Downtown. Slim reconhece a conclusão com a fala flutuante de `Node050`.
- O `destroy_p_proc` em 810 escreve GVAR 390 = 2 se o valor ainda era menor que 2, acrescenta
  300 XP, 50 de karma e 5 de reputação e atualiza as faixas de karma. O PRO de Keeng concede 220 XP
  pelo abate direto. A recompensa ocorre na morte. O checkpoint v14 conserva o corpo, as globais e o XP.
  A restauração exige que o corpo e a conclusão por combate concordem. O limite de registros de combate
  acomoda os novos roedores com base no elenco autenticado, mantendo as validações de identidade e posição.
  [WorldCombat.cs](../../src/Runtime/WorldCombat.cs) [WorldKlamathRats.cs](../../src/Runtime/WorldKlamathRats.cs)

**Diferenças para o CE.** O combate reutiliza a colisão dinâmica no hex central. O CE ajusta a distância
de atores multihex, como Keeng. Os temporizadores de movimento ocioso do `zclrat.int` e o reconhecimento dos
outros moradores entraram na fatia 27 (seção 32).

**Alternativa de desabamento auditada.** `ktcavn1`–`4` respondem a uma explosão do tipo 6 em e2.
Um suporte aciona os demais em cadeia por eventos de 30 ticks. O ramo de conclusão entrega 600 XP uma vez
e escreve a mesma GVAR 390 = 2. O mapa original guarda uma dinamite PID 51 no recipiente do hex 15885/e1.
A navegação dos dados originais alcança o recipiente pelo bueiro e pelas escadas 20090 e 17072. A volta
para e2 usa a escada 14918. Na fatia 13, a colocação aceitava apenas o explosivo PID 85/209.
A integração da dinamite, da cadeia de eventos e dos escombros está na seção 19.

**Verificação.** O `--klamath-travel-report` na RPU aceitou a missão, usou o bueiro e as escadas originais,
derrotou Keeng com ataques do jogador e confirmou a fala 85:400 de Slim na volta. Foram 45 save/loads no
relatório, incluindo o corpo e a conclusão após retornar a Downtown. Um checkpoint com o corpo de Keeng e
GVAR 390 = 1 foi recusado. No Vanilla, o relatório de travessia passou com 12 save/loads.
O Godot headless na RPU abriu o combate da elevação 2 com o elenco e os pacotes de IA verificados
(`KLA001_RAT_ENCOUNTER_OK`). No Vanilla, o `--prl04-test` headless passou. Os 716 grupos do self-test passaram
antes e depois.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 19. Fatia 14 — dinamite e desabamento das Rat Caves

- A prateleira original do hex 15885/e1 contém uma dinamite PID 51. A rota usa o bueiro do Mall, as escadas
  20090 e 17072 e a volta à elevação 2 pela 14918. A preparação usa o PID armado 206 e a detonação usa
  dano 30–50 e raio de cenário 3. O mesmo temporizador continua acionando o explosivo 85/209 do Templo.
  [ExplosiveUseProposal.cs](../../src/Runtime/ExplosiveUseProposal.cs) [ItemUseAllocation.cs](../../src/Runtime/ItemUseAllocation.cs)
- As quatro escoras usam os INT RPU `ktcavn1`–`4` do mapa 11 e os hexes 22300, 26332, 26304 e 18300/e2.
  Uma detonação no raio da quarta inicia a sequência 4 → 1 → 3 → 2, com 30 ticks entre eventos.
  Cada queda grava LVAR 0 e o MVAR correspondente. Ao cair a terceira escora dessa sequência, GVAR 390
  passa a 2 uma vez, com 600 XP, 50 de karma e 5 de reputação. A reentrada remove Keeng se ainda estiver vivo.
  Slim reconhece a conclusão pelo mesmo ramo da rota de combate.
  [WorldRatCollapse.cs](../../src/Runtime/WorldRatCollapse.cs) [WorldKlamathRats.cs](../../src/Runtime/WorldKlamathRats.cs)
- A cadeia projeta 78 registros de cenário, incluindo os bloqueadores invisíveis originais. A navegação usa os
  bloqueadores e o layout mostra as pedras. O checkpoint v14 guarda a causa consumida, o próximo evento e a etapa.
  O carregamento reconstrói os escombros pela tabela autenticada do MAP e dos INTs. O ramo de entrada após
  uma saída antecipada cancela a sequência e projeta o desabamento restante sem entregar a recompensa.
  [WorldRatCollapse.cs](../../src/Runtime/WorldRatCollapse.cs) [WorldSession.cs](../../src/Runtime/WorldSession.cs)

**Diferenças para o CE.** A interface usa a apresentação de cenário do remake para as pedras. O combate já aberto
mantém a malha de navegação do início da luta até o desfecho. O dano letal do desabamento ao jogador usa os
retângulos originais. Os companheiros cobertos pelos scripts de dano do CE ainda não percorrem essa rota no remake.

**Verificação.** O `--klamath-travel-report` da RPU passou com 59 save/loads. O percurso pegou a dinamite da
prateleira, armou no hex 17898/e2 e recuou até 17306/e2, que mantém a volta à escada disponível. O relatório
recarregou a carga antes do disparo e a sequência entre eventos, confirmou 74 hexes antes transitáveis agora
bloqueados, saiu pelo Mall, conversou com Slim e voltou às cavernas para conferir a remoção de Keeng.
A rota de combate também passou no mesmo relatório. O Vanilla passou no relatório de travessia com 12 save/loads.
O Godot headless na RPU confirmou a dinamite armada pela janela de temporizador e a atualização de cenário e navegação
(`KLA001_RAT_COLLAPSE_OK`). O `--explosive-preparation-test` confirmou a detonação pelo relógio e a abertura
original da barreira do Templo na RPU e no Vanilla. O self-test passou com 716 grupos antes e depois.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 20. Fatia 15 — geckos das Toxic Caves e Trapping Caves

| MAP da RPU | Vínculos nativos | SHA-256 |
| --- | --- | --- |
| `klatoxcv.map` | 12 Golden e 2 Little, todos `zcgecko.int` | `233118CB446DB13340ED3C421EE908FE6E639CF5985A5ED682C606F99C795D5C` |
| `klatrap.map` | 4 Golden com `zcgecko.int`, 7 Little e 2 Tough com `zclgecko.int` | `B42F587D68216334A9F3D5FC00DDAF7A65957736F5CA48DBD057E64E0541CA07` |

`zcgecko.int` tem 1432 bytes e SHA-256 `69FD75D646DF4D33F15597D66EE2D0809EF1F77394E5E1072A08A338858BEE8D`.
`zclgecko.int` tem 1158 bytes e SHA-256 `124FEF034972964E65C76236EAA9FE1B26C802777B7CAB30A4059FCAF19FF20A`.

- O combate reconhece os MAPs e vínculos INT acima. `critter_p_proc` pede combate quando a criatura vê o jogador.
  `map_enter_p_proc` põe todos na equipe 49 e atribui o pacote de IA 26. Os PROs dão 55, 60 e 135 XP
  para Little, Tough e Golden, respectivamente. [WorldKlamathGeckos.cs](../../src/Runtime/WorldKlamathGeckos.cs)
  [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)
- No `combat_p_proc` de `zcgecko.int`, um acerto no jogador roda o teste de Sorte −1, inclusive quando a
  armadura absorveu todo o dano. Se o teste falha, o script consome o sorteio genérico e usa o sorteio da área
  2 ou 23, com 0–1 rad antes da resistência. A radiação passa para a sessão quando o combate é liquidado e é
  salva no bloco opcional `Combat.Radiation` do checkpoint v14. [CombatSession.cs](../../src/Runtime/Combat/CombatSession.cs)
  [WorldCombat.cs](../../src/Runtime/WorldCombat.cs)
- `destroy_p_proc` verifica Gecko Skinning no momento da morte. Os Little e Tough geram um pelt PID 276,
  e os Golden geram um pelt PID 277. O recibo opcional `Combat.GeckoPelts` em v14 identifica o corpo de origem.
  O carregamento valida o cadáver e o perk, recria o item e depois restaura a retirada e a custódia.
  Corpos de mortes anteriores à lição de Smiley continuam vazios. [WorldKlamathGeckos.cs](../../src/Runtime/WorldKlamathGeckos.cs)
  [WorldSession.cs](../../src/Runtime/WorldSession.cs)

**Diferenças para o CE.** O início da luta usa as regras de alcance e trajeto do combate do remake. O passeio
aleatório do `critter_p_proc` entrou na fatia 32, e o `pickup_p_proc` não é alcançável (seção 37). A dose acumula e aparece
no log. Os estágios de doença e o tratamento da radiação entraram na fatia 29 (seção 34). As poças (`ktgoo.int`) são uma
rotina diferente, com dano de plasma, proteção das botas e contadores de mutação. As poças, o elevador e a
participação de Smiley no combate ficam fora desta fatia.

**Verificação.** O `--klamath-travel-report` da RPU passou com 67 save/loads e o marcador `KLAMATH_GECKOS_OK`.
Na entrada original, o Little do hex 20314 aplicou 1 rad e morreu antes da lição. Na volta após aprender
Gecko Skinning, a mesma partida ainda tinha o corpo vazio e 1 rad. As caças seguintes renderam seis peles
de Little, Tough e Golden, com saque preservado após recarregar. O Tough de `zclgecko.int` acertou sem
irradiar. O relatório também recusou recibos duplicados e vinculados a geckos vivos.
O Godot headless na RPU passou `--klamath-test` e confirmou o encontro na entrada e os geckos na tela de combate
(`KLA001_TOXIC_GECKOS_OK`). O Vanilla passou no relatório de travessia com 12 save/loads e no Godot headless
`--prl04-test`. O self-test passou com 716 grupos antes e depois.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 21. Fatia 16 — gosma tóxica nas Toxic Caves

- A RPU vincula 27 scripts espaciais ao `ktgoo.int` (1018 bytes, SHA-256
  `240DEDAB4CB8267F4A4017F81FD358032FEFBF55FB211C1FAE0BDD0F751DDD2B`) em `klatoxcv.map`
  (SHA-256 `233118CB446DB13340ED3C421EE908FE6E639CF5985A5ED682C606F99C795D5C`). São três na
  elevação 0 e 24 na elevação 1, com raios de 0 a 4. Cada passo do jogador roda os scripts da mesma
  elevação que alcançam o hex, inclusive quando os raios se sobrepõem. Escadas, espera e recarga
  seguem a regra de posicionamento do CE. [WorldKlamathGoo.cs](../../src/Runtime/WorldKlamathGoo.cs)
  [TempleNavigation.cs](../../src/Preview/TempleNavigation.cs)
- A rotina aplica 2 de dano base de plasma. O CE subtrai o limiar de plasma e depois a parcela inteira
  da resistência. Os cinco PIDs de armadura excluídos no INT ignoram essa rotina. Um par de Rubber Boots
  (PID 262) no inventário protege naquele gatilho e tem 1% de chance de se perder. Na elevação 0, o
  armário PID 188 no hex 23712 contém um par. [WorldKlamathGoo.cs](../../src/Runtime/WorldKlamathGoo.cs)
- Sem proteção, o script acrescenta 2 ao GVAR 132 até marcar GVAR 193 em 1 quando a exposição chega a 30.
  GVAR 133 recebe o dia inteiro de jogo (`game_time / 864000`). A partir daí, o contato mantém o dano de
  plasma. O checkpoint v14 preserva a etapa e revalida a perda de botas contra a custódia dos itens.
  Em combate, os efeitos do passo são aplicados à sessão ao liquidar a luta. [WorldCombat.cs](../../src/Runtime/WorldCombat.cs)
  [WorldSession.cs](../../src/Runtime/WorldSession.cs)

**Diferenças para o CE.** A fatia integra o passo do jogador. Os geckos seguem imunes. O tratamento de
outros atores que carregam botas e a preferência por trajetos que evitam a gosma seguem pendentes.
O estágio posterior da mutação, o elevador e a doença por radiação dos geckos são rotinas separadas.

O `--klamath-travel-report` passou na RPU com 74 save/loads e `TOXIC_GOO_OK`. O relatório cruzou
o limite de mutação com 16 contatos e 32 HP de dano, e recarregou GVAR 132/133/193 com valores 30/1/1.
Outro ramo passou por seis contatos em combate contra geckos e seis na caminhada até o armário original.
As botas protegeram no passo em que se desgastaram, continuaram consumidas após recarregar e o contato
seguinte retomou o dano. O teste headless RPU `--klamath-test` confirmou o gatilho na caminhada (`KLA001_TOXIC_GOO_OK`).
O Vanilla passou no relatório de travessia com 12 save/loads e no Godot headless `--prl04-test`.
O self-test passou com 716 grupos antes e depois. [KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 22. Fatia 17 — gerador e elevador das Toxic Caves

| Fonte RPU (MAP `klatoxcv`, ID 12) | Vínculo | SHA-256 do INT |
| --- | --- | --- |
| Gerador PID `0x02000290`, SID `0x03000000`, hex 18647/e1 | `kcgnratr.int`, 1494 bytes | `6579DE409BD6F0EF7EC2BCA44F25B96DD5D4D717FFCA057B49132BAB51DA4341` |
| Porta PID `0x020001D6`, SID `0x03000001`, hex 15852/e1 | `kclvatr.int`, 2854 bytes | `B3D2476BB811883CFC25246F87005818D16CF9CF77226AED37A4A31BF305C4A2` |
| Espaciais 15652/e1 e 14080/e2, raio 0, stubs de elevador tipo 13 | `zselev01.int`, 556 bytes | `44BC8034E4D4DF1B7EF37190533A55434D043A9E36D352DDA289EA2793B8311C` |

- Reparos do Skilldex ou Tool (PID 75) / Super Tool Kit (PID 308) no gerador rolam Reparos −40.
  Sucesso grava GVAR 601 = 1 sem XP. O clique normal informa se o gerador funciona.
- O `map_enter_p_proc` começa com o trinco fechado. Sem energia, a porta recusa uso, Skilldex e ferramenta.
  Depois do conserto, Arrombar pelo Skilldex pede um dispositivo eletrônico. Electronic Lockpick (PID 77) usa
  Arrombar −40 e Electronic Lockpick MKII (PID 411) usa −20. Sucesso alterna o trinco e concede 85 XP na
  primeira vez. Uma falha crítica ao destrancar emperra o trinco. A ferramenta aceita outra tentativa, e
  abrir a porta destrancada limpa o emperramento. A tentativa com pé de cabra (PID 20) só informa a recusa.
  [WorldKlamathElevator.cs](../../src/Runtime/WorldKlamathElevator.cs) [DoorSession.cs](../../src/Runtime/DoorSession.cs)
- Ao pisar no espacial, o menu oferece os dois destinos do elevador 13 do CE. O botão 1 chega em 16052/e1 e
  o 2 em 14480/e2, ambos voltados a sudeste (rotação 2). A mudança de elevação fecha a porta que ficou para
  trás, inclusive a porta sem script de 14280/e2. O checkpoint v14 preserva energia, posição, estado físico
  da porta e o recibo de XP. Um v14 anterior com o registro bruto da porta fechada adota o trinco inicial do INT.
  [ToxicElevatorPreview.cs](../../src/Preview/ToxicElevatorPreview.cs) [WorldSession.cs](../../src/Runtime/WorldSession.cs)

**Limites no jogo.** As fontes MAP de Electronic Lockpick verificadas ficam em New Reno (mapa 56), Enclave Guard
Barracks (131) e EPA (157). A fonte MAP do MKII fica em Navarro (109). Esses mapas estão fora da campanha
disponível. O relatório carrega o mapa 131 como cenário de teste e recolhe a ferramenta do armário original,
sem oferecer esse deslocamento na campanha. O percurso testado usa a entrada normal das Toxic Caves.
O remake usa um seletor próprio. A animação temporizada do gerador, a limpeza de emperramento na reentrada
tardia que o CE faz e o combate do Sentry Bot continuam pendentes.

O `--klamath-travel-report` passou na RPU com 79 save/loads e `TOXIC_ELEVATOR_OK`. O percurso usou botas de um
armário do Mall, passou por cinco encontros de geckos e atravessou a gosma. Verificou falha
e sucesso em Reparos e na ferramenta, 85 XP uma vez mesmo após retrancar, migração da porta no v14 anterior,
ida ao subsolo, retorno e recarga nas duas paradas. O headless RPU `--klamath-test` acionou o gerador pelo
Skilldex na cena e verificou a recusa do arrombamento comum antes e depois de ligar a energia.
No Vanilla, o relatório de travessia passou com 12 save/loads e o headless `--prl04-test` passou.
O self-test passou com 716 grupos antes e depois.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 23. Fatia 18 — Sentry Bot do subsolo das Toxic Caves

- O ator da RPU está em 15073/e2, offset 411364, PID `0x0100004E`, SID `0x04000010`. O INT
  `kcwupass.int`, índice 1235, tem 832 bytes e SHA-256 `D02351D83953808B0740EDD69131D0A1557AACC8295169C24C06D6740EFC7CDD`.
  `critter_p_proc` ataca o jogador ao vê-lo e `damage_p_proc` pede ataque ao jogador. `map_enter_p_proc`
  aplica a equipe 154. O combate lê do MAP o pacote de IA 32 e os 120 HP originais.
  [WorldKlamathSentry.cs](../../src/Runtime/WorldKlamathSentry.cs) [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)
- O lançador Robo Rocket Launcher PID 270 já está equipado na mão direita do MAP. A arma usa 3 PA, tem
  alcance 30 e rola 10–30 de dano explosivo antes da mitigação. Começa com seis foguetes PID 14 e três
  pilhas de seis PID 274 para recarga. O PRO do ator concede 600 XP ao jogador que o derrota.
  [WorldFirearms.cs](../../src/Runtime/WorldFirearms.cs) [WorldCombat.cs](../../src/Runtime/WorldCombat.cs)
- `destroy_p_proc` está vazio. O CE elimina os itens internos (`ITEM_HIDDEN`) e o PRO do ator também
  bloqueia saque (`CRITTER_NO_STEAL`). O remake mantém as identidades MAP na contabilidade interna,
  recusa abrir o saque do cadáver e preserva o desfecho e a munição gasta no checkpoint v14. O armário
  original em 21671/e2 contém Combat Armor Mark II (PID 381) e Bozar (350).
  [ItemTransferSession.cs](../../src/Runtime/ItemTransferSession.cs) [WorldSession.cs](../../src/Runtime/WorldSession.cs)

**Diferenças para o CE.** O lançador usa a resolução de impacto direto explosivo existente. Faltam a explosão
em área no impacto ou erro do foguete e o contador de baixas por tipo. A cena usa a representação genérica
de criatura enquanto o Sentry carece de modelo 3D no projeto. O acesso ao Electronic Lockpick no jogo
depende dos mapas descritos na fatia anterior.

O `--klamath-travel-report` da RPU passou com 81 save/loads e `TOXIC_SENTRY_OK`. O percurso desceu pelo elevador,
entrou em combate por detecção do Sentry e usou rolagens determinísticas. A IA acertou o jogador com um foguete
de 30 HP e fez três recargas de seis foguetes PID 274. O jogador derrotou o robô, recebeu 600 XP, saqueou a armadura
e o Bozar do armário e voltou pelo elevador. O save/load preservou o cadáver, a carga final vazia, os itens recolhidos
e o XP. O headless RPU `--klamath-test` posicionou o jogador na chegada nativa 14480/e2 para verificar a apresentação
do Sentry e o início do combate com o lançador carregado. O self-test passou com 716 grupos antes e depois.
No Vanilla, o relatório de travessia passou com 12 save/loads e o headless `--prl04-test` passou.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 24. Fatia 19 — Mr. Handy e cartão amarelo no Canyon

- O Canyon RPU (`klacanyn.map`, mapa 48, SHA-256 `8B588AC5C5C03485E053321E29F937D8304CC45C9683869647EBA7D2FDF0F08D`)
  recebe o jogador de Downtown no hex 20060/e0 com rotação 3. A saída original 19452 retorna a 17935/e0
  de Downtown com rotação 2. O Weak Mr. Handy nativo está em 18472/e0 (PID `0x010000AC`, SID `0x04000002`,
  offset 143532). O `kcrob.int` original tem 2836 bytes e SHA-256
  `0767B9883236484DC7145337A8FBE1399F66DC93F37B546FF00F70C08D0FBCC9`.
  [WorldKlamathCanyon.cs](../../src/Runtime/WorldKlamathCanyon.cs)
- O `map_enter_p_proc` arma LVAR 0 = 2 e define equipe 80 e IA 145. A lesão inicial usa `critter_injure(self, 8)`
  e faz o movimento custar 4 PA por hex. O `critter_p_proc` troca LVAR 0 para 1 ao detectar o jogador e
  pedir combate. A morte dá 200 XP do PRO. O `destroy_p_proc` original roda no intérprete auditado e
  atualiza as faixas de karma quando o jogador é a fonte. No cenário neutro do relatório, GVAR 41 passa a 1
  e os valores de karma e reputação ficam iguais. [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)
  [WorldCombat.cs](../../src/Runtime/WorldCombat.cs)
- Os corpos do Enclave em 17102 e 19701/e0 já estão mortos no MAP. O oficial em 19701 (offset 157140)
  traz o Yellow Reactor Keycard (PID 305). O razão restaura o saque como retirada desse corpo original,
  sem lançar uma morte de combate ou XP. O robô tem inventário vazio. Os seis componentes do destroço
  são cenário inspecionável e o cartão pode ser recolhido independentemente do `destroy_p_proc` do robô.
  [WorldSession.cs](../../src/Runtime/WorldSession.cs) [ItemTransferSession.cs](../../src/Runtime/ItemTransferSession.cs)

**Diferenças para o CE.** A cena usa representações genéricas para o robô e o destroço. O combate reaproveita
a movimentação existente. A pegada multihex na exploração vem do MAP, enquanto a movimentação em combate usa
o centro do ator. A iluminação sazonal e a mensagem de entrada do `klacanyn.int` ficam fora da fatia. A mensagem
entrou na fatia 26 (seção 31). A cópia RPU do `klacanyn.int` não zera o GVAR 27; quem o zera é o `klaratcv.int`.

O `--klamath-travel-report` da RPU passou com 87 save/loads e `KLAMATH_CANYON_OK`. O robô detectou o jogador
em 19269/e0 na rota desde a entrada, morreu na luta e concedeu 200 XP. O relatório recolheu o cartão do corpo
de 19701 e verificou o abate, GVAR 41 e o cartão após retornar a Downtown e recarregar. O Godot headless RPU
`--klamath-test` confirmou os seis destroços, os dois corpos originais, o saque pela interface e o início do combate
(`KLA001_CANYON_OK`). O Vanilla passou no relatório de travessia com 12 save/loads e no headless `--prl04-test`.
O self-test passou com 716 grupos antes e depois. [KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 25. Fatia 20 — Smiley no combate da escolta

Começada pelo Codex (preview e teste Godot) e terminada pelo Claude (runtime, checkpoint e relatório), em 25/11/2026.

- O `kcsmiley.int` RPU (12060 bytes, SHA-256 `7A2A45D3D91CEE9DB59DAACC3C84384B5F284301B06BD706BC48A6DA514F75FF`)
  coloca o Smiley na equipe 43 com IA 24 no `map_enter_p_proc`. O `combat_p_proc` muda a equipe para 0 no
  mapa 12 enquanto GVAR 197 < 2, GVAR 205 == 0 e a distância até o jogador fica abaixo de 7 hexes.
  [WorldKlamathSmiley.cs](../../src/Runtime/WorldKlamathSmiley.cs)
- Durante a escolta, o Smiley entra na luta da elevação do jogador, na posição projetada da escolta:
  - Na equipe 0, joga os próprios turnos com a IA 24 (`CombatantState.FromEscort`). Não é membro do grupo, nem fica sob controle do jogador.
  - Na equipe 43, entra passivo e só age se for atingido.
  - A equipe é decidida na abertura da luta. O CE também roda o `combat_p_proc` a cada turno, e a troca no meio da luta não é modelada.
  [CombatantState.cs](../../src/Runtime/Combat/CombatantState.cs) [WorldCombat.cs](../../src/Runtime/WorldCombat.cs)
- Golpes do jogador rodam o `damage_p_proc`, que grava GVAR 205 = 1. A morte roda o `destroy_p_proc` no
  intérprete auditado. Ele grava GVAR 197 = 4 e, se o jogador foi a fonte, aplica as faixas de karma.
  A escolta termina e o corpo fica onde ele caiu. [WorldArroyoHostility.cs](../../src/Runtime/WorldArroyoHostility.cs)
- Ao fim da luta, o Smiley vivo segue a escolta do hex em que terminou. Os HP e membros aleijados ficam numa
  linha de sobrevivente que acompanha a escolta.
- O corpo grava o XP que a morte deu, no campo opcional `DefeatedCritter.Experience` (v14), escrito só para
  o Smiley, porque um gecko também pode matá-lo. O carregamento aceita o corpo e o sobrevivente na elevação da escolta.
  Também confere que GVAR 197 = 4 corresponde ao corpo e que a linha de sobrevivente fica na posição da escolta.

**Diferenças para o CE.** A equipe não muda no meio da luta. O passeio do `critter_p_proc` em combate segue o
da escolta (fatia 12). O ramo de furto pego (LVAR 5 == 2 → ataque) não é modelado para o Smiley.

O `--klamath-travel-report` da RPU passou com 89 save/loads e `SMILEY_COMBAT_OK`, a partir do save da escolta
na superfície (e0):
- **Luta contra os geckos:** o Smiley entrou na equipe 0 com IA 24 e deu 4 golpes, todos em geckos. Terminou com 50 HP e a escolta seguiu do hex 20683.
- **Traição:** o jogador o atacou. GVAR 205 = 1, GVAR 197 = 4, karma −10, e a morte deu os 100 XP do PRO. O save/load manteve o corpo e o XP.
- **Self-test:** 716 grupos.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 26. Fatia 21 — Whiskey Bob, Jenny, Aldo e Sally em Downtown

- As conversas RPU de quatro moradores de Downtown rodam no intérprete auditado. Os programas entram como cópias fixadas
  de `rpu.dat`, e outras cópias deixam o morador calado:

  | Script | Bytes | SHA-256 |
  | --- | --- | --- |
  | `kcbob.int` (Whiskey Bob) | 14010 | `F13E4E3F1F0C5975719B1DAE79C6CA9D7F0BF61B016F988C36AB0A3938BFA224` |
  | `kcjenny.int` | 10326 | `F71E72742DF7F51EE729336DE9853C68C16774C599B95F49CC884C85E611797B` |
  | `kcaldo.int` | 10194 | `EAC808A23F544E78658FCE3E24260332F0007A53A1A4851C44F677414A64C47C` |
  | `kcsally.int` | 13102 | `F97E24B28743C3D49333CDC621DA86D8EA2A1081DA17776AB6FC88F5C0C32323` |

  [KlamathTownsfolk.cs](../../src/Runtime/KlamathTownsfolk.cs) [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)
- Saves feitos antes desta fatia continuam válidos: o perfil aceita a impressão digital anterior (`BeforeTownsfolkFingerprint`).
- `party_count` (metarule 16) vale fora da conversa do Sulik, como no CE: o jogador mais o grupo. A Sally lê esse valor.
- A Jenny marca a área 1 (Den) como conhecida (`mark_area_known(0, 1, 1)`). O save guarda o estado em `KnownAreas`.
  O Den ainda não aparece no mapa-múndi, porque a área e os mapas dele estão fora do escopo do KLA-001.
- Nenhum dos quatro dá XP nos caminhos explorados. Bob grava os GVARs 198 e 458, Sally os GVARs 194 e 358.
  O significado dessas variáveis não foi lido.

**Relatório.** O `--klamath-talk-report` sorteia as rolagens de script (`random`, `do_check`, `roll_vs_skill`) de
uma única sequência com semente fixa. Antes, o barter do Slim às vezes não era alcançado, porque dependia de
`Random.Shared`, e isso derrubava o passo `klamath-talk` da validação de vez em quando.

**Diferenças para o CE.** Os ramos de cada conversa além da profundidade 7 não foram percorridos: o Aldo parou nos
400 caminhos sem esgotar a árvore. O `critter_p_proc` (passeios e falas flutuantes) desses moradores não roda.
O mesmo vale para os demais moradores de Downtown (`kcitizen`, `kchild`, `kcbgirl`, `kcbhcust`, `kcggcust`,
`kcyellow`, `hcsulvan`) e para os tramperos do Mall (`kctrapr`).

O `--klamath-talk-report` da RPU passou com 59 save/loads e `KLAMATH_TALK_OK`:
- Bob: 196 caminhos, árvore esgotada.
- Jenny: 336 caminhos, árvore esgotada. O caminho `[2,1,1,1,2,0]` marca o Den, e o save/load mantém a marca.
- Sally: 363 caminhos, árvore esgotada.
- Aldo: 400 caminhos, árvore não esgotada.

No Vanilla, os quatro ficam calados (`NoScript`). O self-test passou com 716 grupos.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 27. Fatia 22 — os demais moradores de Downtown e os tramperos do Mall

- Mais oito programas RPU fixados (`rpu.dat`) rodam no intérprete auditado, em 37 personagens, dos quais 14 no Mall:

  | Script | Bytes | SHA-256 | Quem |
  | --- | --- | --- | --- |
  | `kcitizen.int` | 4208 | `C41945707A4B31E92AF2E580C2850F9D976A3BFE598C596DD5412C8A723FC823` | cidadãos (Downtown e Mall) |
  | `kchild.int` | 5362 | `189D9BB70672F8D932F8D9633BC4279F72E77271741CD8B781ECD219748EEE6B` | crianças (Downtown e Mall) |
  | `kcbgirl.int` | 4370 | `4242469D3B40E6BC78F93F8C77EC64BD99430276A608C029575CF6BE00F26BA8` | atendentes dos banhos |
  | `kcbhcust.int` | 4480 | `DB2578CE1C05FD6B901B4715888BEF927B926E661FAFC724A75E046E25D69652` | fregueses do Buckhorn |
  | `kcggcust.int` | 4400 | `3FAD194895A71CD45948B7BD3AEB66FD7BDCA2F611DC3A6AE34FB99D4A4F4DF1` | fregueses do Golden Gecko |
  | `kcyellow.int` | 7896 | `51A98E68CE04A7797FFE38EE8985262370DCA54B9432A68965E2A06C7B37639C` | o cão Yellow |
  | `hcsulvan.int` | 12524 | `838A9BB69191F6255BE5C8001EC13580D83B34B5C98DE141460D560FF4E14D9B` | John Sullivan |
  | `kctrapr.int` | 6298 | `35F96525162ECC9F94954076601E1635BE6B8E6A009C95DE317242A99E8EC90C` | tramperos do Mall |

  [KlamathTownsfolk.cs](../../src/Runtime/KlamathTownsfolk.cs) [WorldScriptDialogue.cs](../../src/Runtime/WorldScriptDialogue.cs)
- Os cidadãos, crianças, fregueses, atendentes e tramperos só falam por `float_msg`. A conversa termina na hora e a
  fala vai para o log de diálogo do HUD. O balão sobre a cabeça não é desenhado.
- O Yellow tem uma conversa curta, de 9 caminhos. John Sullivan tem 52 caminhos, e um deles (`[0,1,0,0,2]`) dá 150 XP
  e mexe no karma (GVAR 0).
- Os saves continuam válidos: o perfil aceita a impressão digital anterior à fatia 21 e a da fatia 21
  (`FirstTownsfolkFingerprint`).

**Diferenças para o CE.** O balão flutuante e o `critter_p_proc` desses moradores (passeios, falas espontâneas)
não estão modelados. O que a aula de John Sullivan ensina, além do XP e do karma, não foi lido.

O `--klamath-talk-report` da RPU passou com `KLAMATH_TALK_OK`. Os 41 falantes cobertos pelos 12 programas dos moradores
(27 em Downtown e 14 no Mall) rodam sem opcode faltando, e cada um produz pelo menos uma fala. No Vanilla, os 41
ficam calados (`NoScript`). O self-test passou com 716 grupos. [KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 28. Fatia 23 — os moradores entre uma conversa e outra

- O `critter_p_proc` e o `timed_event_p_proc` das cópias RPU fixadas na fatia 22 rodam no tempo de exploração, no
  mesmo ritmo do passeio dos aldeões de Arroyo. No CE, um script de critter roda por tick de fundo, fora de combate e
  de diálogo, sem filtro de elevação (`_script_chk_critters`). [WorldKlamathAmbient.cs](../../src/Runtime/WorldKlamathAmbient.cs)
  - **Passeio:** os cidadãos (`kcitizen`, @1306) e o Yellow (`kcyellow`, @1680) sorteiam `random(0,100) == 1`. Depois
    de `random(17,37)` segundos (no Yellow, `random(6,21)`), vão até `tile_num_in_direction(hex atual, random(0,5),
    random(3,7))`. O cidadão anda e o Yellow corre. A posição final é salva como sobrevivente, e o restore aceita esses
    andantes (`AmbientWalker`). O trecho de caminhada foi extraído do passeio de Arroyo (`WalkCritterTo`).
  - **Falas espontâneas:** as atendentes dos banhos (`kcbgirl`) e os fregueses do Buckhorn e do Golden Gecko
    (`kcbhcust`, `kcggcust`) sorteiam `random(0,200) == 1`. Depois de `random(17,37)` segundos, rodam `saysomething`
    no intérprete auditado se o dude estiver a menos de 3 hexes. A linha vai para o log do HUD
    (`TakeTownsfolkLines`, [CritterRunPreview.cs](../../src/Preview/CritterRunPreview.cs)).
  - **Avaliação nos banhos:** os nós 18 a 20 da Sally fazem `set_map_var(16, 1)`. Com a MVAR 16 em 1 e o dude a menos
    de 3 hexes, a atendente zera a MVAR e roda `rate_dude`, que comenta o dude pelo sexo, pela força e pelo carisma.
  - O ramo de `map_var(6) == 1` dos fregueses (`thanks`) está no runtime, mas nenhum script auditado liga a MVAR 6.
- Os temporizadores pendentes não são salvos, como no passeio de Arroyo. Um reload descarta um passeio ou uma fala
  que ainda não tinha acontecido.

**Diferenças para o CE.** O primeiro ramo de cada `critter_p_proc` não roda: a fuga do morador ferido
(LVAR 4 == 2 ou LVAR 5 == 1; nas atendentes, GVAR 68, GVAR 603 ou LVAR 0 == 1) e o ataque do Yellow (LVAR 5 == 2).
Enquanto essas condições valem, o morador fica parado. Hoje nenhum caminho de jogo as liga, porque não há combate
contra moradores. O Yellow seguindo o dude (LVAR 7 == 1) também fica de fora, já que nenhum script auditado liga essa
variável. Ficam fora ainda:
- as crianças (`kchild`), que seguem o dude ou fogem dele (cobertas na fatia 24, seção 29; o bytecode não tem furto);
- a Jenny, que com a MVAR 16 em 1 abre a conversa sozinha (`dialogue_system_enter`, também na fatia 24);
- o balão sobre a cabeça.

Os tramperos e os moradores com nome não têm rotina ambiente: o `critter_p_proc` deles só ataca ou foge.

No `--klamath-talk-report` da RPU (`KLAMATH_TALK_OK`, rolagens com semente fixa e tempo em passos de 10 ticks), em
30 minutos andaram 7 de 7 andantes no Downtown (o Yellow entre eles) e 4 de 4 no Mall, e o save/load manteve as
posições. Ao lado de uma atendente e de um freguês de cada bar, o dude ouviu uma fala de cada um. Depois do caminho
`[0,0,0,0,0]` da Sally, a atendente ao lado avaliou o dude e zerou a MVAR 16, e o save/load manteve a MVAR zerada.
No Vanilla, os programas não estão fixados e nada disso roda. O self-test passou com 716 grupos, e a `Validate-Temple`
passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 29. Fatia 24 — as crianças e a Jenny

- **Crianças (`kchild`, @1104, cópia RPU fixada).** O bytecode não tem furto: o único gancho de item é o
  `pickup_p_proc`, que marca LVAR 4 = 2 quando o dude pega algo da criança. O que roda agora
  ([WorldKlamathAmbient.cs](../../src/Runtime/WorldKlamathAmbient.cs), `ChildRound`):
  - **Corrida no temporizador:** o mesmo sorteio do Yellow (`random(0,100) == 1`, `random(6,21)` s). O
    `timed_event_p_proc` desconta o descanso (var 11) e, com a var 7 ligada (1 na inicialização), corre 3 a 7 hexes.
  - **Reputação de Klamath (GVAR 48; com o perk 39, o valor absoluto):** abaixo de 6 a criança desconfia, de 6 em
    diante ela acompanha o dude.
  - **Desconfiada:** quando o dude mudou de hex (var 13) e está a menos de 2 hexes, à vista (`obj_can_see_obj`, pela
    `CritterSight`), ela se marca (var 8). Na chamada seguinte sorteia um hex `random(0,5)`/`random(3,7)` adiante e
    só corre até ele se ficar mais longe do dude. Ao chegar, flutua o `Node901` (msgs 150 a 168).
  - **Acompanhando:** a menos de 5 hexes ela conta `random(3,6)` aproximações (var 10). A menos de 6 hexes flutua uma
    vez o `Node903` (msgs 190 a 223); se o dude se afasta mais de 5, corre para um hex vizinho dele. Na última
    aproximação descansa 3 temporizadores (var 11) e volta às corridas.
- **Jenny (`kcjenny`, @2440).** Com a MVAR 16 em 1 (nós 18 a 20 da Sally) e o dude a menos de 3 hexes, o
  `critter_p_proc` chama `dialogue_system_enter`. O runtime guarda o pedido (`TownsfolkTalkRequest`) e pausa os
  moradores. O preview para o dude no próximo hex e abre a conversa como um clique
  ([CritterRunPreview.cs](../../src/Preview/CritterRunPreview.cs), `OpenTownsfolkTalkRequest`). O `talk_p_proc` dela
  (@4734) zera a MVAR 16, então ela não pede de novo.
- As variáveis de programa (`fetch_global`/`store_global`) vivem no programa e recomeçam com o mapa, como no CE. Não
  são salvas; as posições, sim (sobreviventes).
- As falas espontâneas agora levam a chave de quem falou (`TakeTownsfolkRemarks`).

**Diferenças para o CE.** Continua de fora a fuga da criança ferida ou roubada (LVAR 4 == 2 ou LVAR 5 == 1): enquanto
vale, ela fica parada. Também ficam de fora o `push_p_proc` (empurrar reinicia a contagem), o temporizador
`fixed_param 2` (nenhum script auditado o agenda) e o balão sobre a cabeça. No CE a fala do `Node901` sai quando o
corpo chega; aqui o mundo move a criança de uma vez e a fala sai na rodada seguinte, enquanto a corrida ainda é
desenhada. Quem pede a conversa primeiro entre a Jenny e uma atendente (as duas leem a MVAR 16) segue a ordem dos
scripts no mapa.

No `--klamath-talk-report` da RPU (`KLAMATH_TALK_OK`):
- **Passeio:** em 30 minutos andaram 12 de 13 andantes no Downtown (5 crianças e o Yellow entre eles) e 8 de 8 no
  Mall (4 crianças).
- **Falas e avaliação:** só contam falas de quem tem o programa testado. A avaliação depois da Sally continua igual.
- **Criança desconfiada (GVAR 48 = 0):** a criança `:155428` correu de 15058 para 15652, a 7 hexes do dude, e disse
  "I'm not afraid of you!".
- **Criança que acompanha (fixture GVAR 48 = 10, como depois de pagar a dívida do Sulik):** a mesma criança disse
  "Are you from far away?". O dude andou 8 hexes; ela correu até ficar a 1 hex dele, disse "Whatcha doing?", e o
  save/load manteve a posição.
- **Jenny:** depois do caminho da Sally, ao lado dela, a conversa abriu sozinha. Cinco escolhas a levaram ao fim, a
  MVAR 16 ficou em 0 e ela não pediu de novo.

No Vanilla o relatório passa sem o bloco ambiente. O self-test passou com 726 grupos, e a `Validate-Temple` passou com
35/35 na RPU e 34/34 no Vanilla. A primeira rodada no Vanilla falhou no `godot-prologue`, em `CheckPartyFight`
(nenhum hex alcançável ao lado do Tough Lil Gecko de argarden). Esse caminho não passa por Klamath, e a segunda rodada
passou: é uma instabilidade do teste, não desta fatia.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 30. Fatia 25 — o fim do roubo de gado

- **A parte paga na Grazing.** O `kcdunton` decide se o irmão aparece só no `map_enter_p_proc`. O `rustle_status`
  (@12328) liga a var 16 com GVAR 179, 180 ou 182 em 1 e a desliga com GVAR 77, 76, 70, 188 ou 184 em 1; o
  `should_i_be_here` (@12658) mostra ou esconde o irmão por ela. Nada mais o chama com o mapa carregado: o `scamper`
  depende de um temporizador que a Grazing nunca agenda depois do roubo. Os irmãos que viram o Torr ser distraído
  ficam até o dude sair. A conversa deles (var 10 = 3 no mapa 14, `checkarea`) chega ao `Node008` com GVAR 77 = 1 e
  paga ali: `Node985 → Node009`, com 50 caps, cinco carnes secas, 150 XP, karma −60, GVAR 181 = 1 e GVAR 182 = 3. A
  projeção dos Duntons (`GrazingDuntonsAtEntry`, `GrazingJustRustled`) segue isso e passou a ler o GVAR 180, ligado pelo
  outro acordo com os irmãos (`Node993`/`Node012`). [WorldKlamathGrazing.cs](../../src/Runtime/WorldKlamathGrazing.cs)
- **Os brâmanes no curral do Downtown.** Com GVAR 77 = 1, o `kladwtwn` (@9738) cria `create_object_sid(0x100000A, 0,
  0, 1389)` com equipe 6 e `critter_attempt_placement` em 12093. Cria outro em 11700, 12483 e 13100 enquanto
  `4 − GVAR 74` (a manada menos os brâmanes mortos) passar de 1, 2 e 3; o primeiro sai sempre. O SID 1389 é a linha
  1388 do `scripts.lst` da RPU (`sid − 1`, como no CE): `kcdunbra.int`, "Dunton's brahmin in Klamath". O runtime usa
  `PlaceSpawnedCritter`. O checkpoint guarda o curral como critters criados, e o restore aceita até quatro brâmanes
  no Downtown com GVAR 77 = 2 e o `kladwtwn` verificado (`ValidateRustledHerd`,
  [WorldArgardenGeckos.cs](../../src/Runtime/WorldArgardenGeckos.cs)).
- **Nocaute do Torr: não existe no bytecode.** Só o texto 405 do Dunton o menciona ("knock him unconscious").
  - Nem o `kctorr`, o `kcdunton`, o `klagraz` ou o `kladwtwn` leem `critter_state`.
  - O `map_exit_p_proc` do `klagraz` (@2180) só olha a MVAR 4: com o Torr no mapa e GVAR 179 = 1, grava GVAR 76 = 1 e
    GVAR 102 = 3.
  - Nocautear o Torr e sair, portanto, falha o roubo, no CE e aqui.

**Diferenças para o CE.** O `kcdunbra` dos brâmanes criados não roda. No CE, o `map_enter_p_proc` dele agenda o
esterco a cada 120 a 300 segundos; os mugidos e o passeio nunca são agendados. A descrição (`description_p_proc`, com
o teste de Percepção e a MVAR 19 da RPU) e as reações a empurrões e itens também não rodam. Os brâmanes ficam parados
no curral e podem ser atacados como os outros critters criados.

No `--klamath-talk-report` da RPU (`KLAMATH_TALK_OK`, `DUNTON_RUSTLING_OK`):
- **Cobrança na Grazing:** depois do `Node930` e da saída do Torr, os irmãos continuaram visíveis na Grazing.
  `Node008 → Node985 → Node009` pagou 50 caps, cinco carnes secas e 150 XP, com karma −70 no total. De volta ao
  Downtown, nenhum irmão ofereceu o `Node985`, e o curral tinha quatro brâmanes. O save/load conferiu cada etapa.
- **Curral no caminho original:** depois do save/load, os quatro brâmanes estavam em 12093, 11700, 12483 e 13100
  (`spawn:9:critter:1` a `4`).

No Vanilla o relatório passa, e o `kladwtwn` não verificado não cria o curral. O self-test passou com 726 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 31. Fatia 26 — a chegada aos mapas de Klamath

- Os scripts de mapa de Klamath (cópias RPU fixadas por tamanho e SHA-256 em `KlamathEntry`) abrem o
  `map_enter_p_proc` com `if (metarule(14, 0)) display_msg(message_str(LISTA, 100))`. A frase "You have entered ..."
  vai para o log do HUD na primeira visita (`TakeMapEntryLines`), pelas duas rotas: transição de mapa e mapa-múndi
  ([TempleTravelPreview.cs](../../src/Preview/TempleTravelPreview.cs),
  [WorldMapPreview.cs](../../src/Preview/WorldMapPreview.cs)).

  | Mapa | Script | Lista | Mensagem 100 |
  |---:|---|---:|---|
  | 9 | `kladwtwn.int` | 219 | You have entered a small town called Klamath. |
  | 10 | `klamall.int` | 963 | You have entered Trapper Town. |
  | 11 | `klaratcv.int` | 1486 | You enter a series of tunnels beneath Trapper Town. The smell of rat droppings is quite strong. |
  | 12 | `klatoxcv.int` | 311 | You have entered the toxic caves. |
  | 13 | `klatrap.int` | 964 | You have entered a wooded area. |
  | 48 | `klacanyn.int` | 342 | You have entered a canyon near Klamath. |

  A Grazing já tinha a sua (`RunGrazingEnter`).
- **Carisma no Downtown.** Na mesma primeira visita, o `kladwtwn` (@980) soma à reputação de Klamath (GVAR 48) o
  Carisma acima de 5: `var 6 = get_critter_stat(dude, 3); if (var 6 > 5) { var 6 -= 5; GVAR 48 += var 6; }`.
- **GVAR 27.** O `klaratcv` zera o GVAR_LOAD_MAP_INDEX (27) a cada entrada. O `klacanyn` RPU não o zera.
- O gancho (`RunKlamathEntry`, [WorldKlamathEntry.cs](../../src/Runtime/WorldKlamathEntry.cs)) roda antes do
  restante do `kladwtwn` (`RunRustledHerdArrival`). A primeira visita é a do `_enteredMaps`, salvo no checkpoint.

**Diferenças para o CE.** Fica de fora o restante dos `map_enter_p_proc`: a iluminação sazonal, o `override_map_start`
do Downtown, o GVAR 188 e os ramos do `klatoxcv`. Nada disso roda no Vanilla, onde os scripts de mapa não estão
fixados.

No `--klamath-travel-report` da RPU (`KLAMATH_TRAVEL_OK`), um dude com Carisma 8 percorreu Downtown, Mall, Downtown,
Trapping Caves, Canyon, Rat Caves e Toxic Caves:
- cada mapa mostrou a sua frase uma vez, e o segundo Downtown não mostrou nenhuma;
- o GVAR 48 subiu 3, e o GVAR 27 ficou em 0 nas Rat Caves;
- depois do save/load, Canyon e Downtown não repetiram nada.

O relatório também passou no Vanilla, assim como o `--klamath-talk-report` da RPU. O self-test passou com 726 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 32. Fatia 27 — os ratos ociosos e o reconhecimento da cidade

- **Ratos ociosos.** Os 16 roedores do Mall e os 42 das Rat Caves ligados ao `zclrat.int` RPU (1286 bytes, SHA-256
  `96D8BEA9…`, `KlamathRats.Actor.Rat`) andam sozinhos, como as criaturas do Templo:
  - o `map_enter_p_proc` agenda o primeiro evento para daqui a `random(1, 5)` segundos;
  - o `timed_event_p_proc`, fora de combate e com o rato vivo, anda até
    `tile_num_in_direction(hex, random(0, 5), random(1, 3))` e reagenda o próximo para `random(3, 5)` segundos.

  O caminho é o do `WorldWander` (pathfinder do CE, posição final salva como sobrevivente, eventos pendentes no
  checkpoint). O Keeng Ra'at (`kcratgod.int`) não agenda nada. [WorldWander.cs](../../src/Runtime/WorldWander.cs)
- **Reconhecimento.** Com o GVAR 390 em 2 (Keeng morto ou soterrado), as conversas RPU fixadas reconhecem o fim dos
  ratos, sem código novo no intérprete:
  - os tramperos do Mall (`kctrapr`, `talk_p_proc` @3568) passam ao `Node004`, com as falas 170–181
    ("I hated the rats here. I'm sure glad they're gone.");
  - o `Node019` do Whiskey Bob tira a opção 293 e o trecho 2903 ("gigantical rats");
  - o `Node018` do Sajag tira a opção 292 e o trecho 2902 ("rodents of unusual size").

  Os dois só chegam a esses nós depois de uma bebida paga (`Node910` do Bob e `Node904`/`Node905` do Sajag tiram caps).

**Diferenças para o CE.** O quadro de avisos de Downtown (`ksbboard.int`, que esconde o aviso dos ratos com o GVAR 390
em 2) entrou na fatia 28 (seção 33). Os ratos do Mall no Vanilla não andam: lá o
`zclrat.int` não é a cópia RPU fixada.

No `--klamath-travel-report` da RPU (`KLAMATH_TRAVEL_OK`, 102 save/loads):
- **ratos:** em cópias da rota, 11 dos 16 ratos do Mall e 31 dos 42 das Rat Caves andaram em 6 s, nas três elevações das
  cavernas. Cada um ficou na sua elevação, a até 6 hexes. Os eventos e as posições voltaram iguais depois do save/load;
- **reconhecimento:** antes da missão, Bob e Sajag falam dos ratos, e os 6 tramperos dizem outras falas. Depois de
  derrotar o Keeng, os dois deixam o assunto, e os 6 tramperos dizem a fala 170. Os caps das bebidas são os 101 dos
  recipientes abertos de Downtown.

O `--klamath-travel-report` também passou no Vanilla, e o `--klamath-talk-report` passou na RPU e no Vanilla. No passeio
da fatia 23, o teste do Mall agora deixa de fora os ratos, que andam pelo seu próprio temporizador. O self-test passou
com 726 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla. Duas rodadas anteriores do Vanilla caíram em passos que leem e gravam arquivos de teste em `.local` (`godot-cover` e `godot-preview`), sem relação com a fatia; o mesmo `--preview-test` passou ao repetir.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 33. Fatia 28 — o quadro de avisos de Klamath

- O quadro de avisos fica em Downtown (cenário PID `0x2000254`, hex 25086/e0, perto da entrada). Ele roda a cópia RPU
  fixada do `ksbboard.int` (2302 bytes, SHA-256 `1DDA6BC1FFB30B02AEBFED05400EC1AA0E9C09D6CC81CD774BDA7274A68BC19A`).
  O programa fica fora do conjunto de diálogos do perfil (`BoardProgram`, como o `KeengDeathProgram`), então a
  impressão digital do perfil e os saves anteriores não mudam. [WorldKlamathBoard.cs](../../src/Runtime/WorldKlamathBoard.cs)
- **Uso.** O `use_p_proc` abre a conversa pelo intérprete auditado (`BeginScriptUse`):
  `start_gdialog(265, self, 4, -1, -1)`, depois `Node009` para IQ abaixo de 4 e `Node001` nos demais.
  - O `Node001` lista os avisos (mensagens 120–190). Ele esconde o aviso dos ratos do Slim (160, `Node006`) com o
    GVAR 390 em 2, e o do Smiley desaparecido (180, `Node004`) quando o GVAR 197 não é 0, 1 nem 4.
  - O `Node004` grava o GVAR 465 = 1.
  - O `Node009` (IQ baixo) mostra só o desenho do Torr (460).
- **Intérprete.** O `combat_is_initialized` (`0x8128`) entrou no subconjunto de diálogo com o valor 0: conversa
  nenhuma abre em combate. [IntDialogueMachine.cs](../../src/Runtime/IntDialogueMachine.cs)
- **Prévia.** O quadro entra nos objetos interativos. Clicar nele leva o dude até o lado do quadro e abre a janela de
  diálogo clássica. [FriendlyInteractionPreview.cs](../../src/Preview/FriendlyInteractionPreview.cs)
  [InteractionHighlights.cs](../../src/Preview/InteractionHighlights.cs)

**Diferenças para o CE.** No Vanilla, o `ksbboard.int` (4198 bytes) não é a cópia fixada, e o quadro continua como
cenário comum.

**Verificação.**
- `--klamath-talk-report` da RPU (`KLAMATH_TALK_OK`): com IQ 6, o quadro abriu os 8 avisos. Cada um respondeu com a sua
  mensagem e fechou sem XP, e só o `Node004` gravou o GVAR 465, que voltou igual depois do save/load. Com IQ 3, abriu o
  `Node009` e o desenho do Torr. No Vanilla, o quadro não abre.
- `--klamath-travel-report` da RPU (`KLAMATH_TRAVEL_OK`, 104 save/loads): na rota real, o aviso dos ratos aparece antes
  da missão e some depois da morte do Keeng.
- Godot headless na RPU (`KLA001_BULLETIN_BOARD_OK`): o clique no quadro abriu a janela com 6 avisos. Naquele ponto do
  teste, o desabamento já tinha posto o GVAR 390 em 2 e o resgate do Smiley tinha posto o GVAR 197 em 3. A janela leu o
  desenho do Torr e fechou.
- Os relatórios também passaram no Vanilla. O self-test passou com 726 grupos.
A `Validate-Temple` passou com 35/35 na RPU (com o marcador `KLA001_BULLETIN_BOARD_OK` no `godot-klamath`) e 34/34 no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 34. Fatia 29 — doença por radiação e tratamento

**Doença** (CE `critter.cc`; [WorldRadiation.cs](../../src/Runtime/WorldRadiation.cs)):
- Uma dose positiva já reduzida pela resistência marca o dude como irradiado (`CRITTER_RADIATED`, `ExposeRadiation`).
  Doses de 10 ou mais mostram a mensagem 1007 do `misc.msg`. A mordida do Golden Gecko passa a usar esse caminho.
- **Meia-noite** (`gameTimeEventProcess` → `_critter_check_rads`). Se o dude foi irradiado, o nível vem dos rads (acima
  de 99, 199, 399, 599 e 999). Ele rola Resistência (1–10 contra EN + 2, 0, −2, −4, −6, −8), e uma falha piora o nível em
  um. Se o nível ficar acima do último evento na fila, entra um evento de dano para daqui a 4–18 horas.
- **Evento de dano** (`radiationEventProcess`). Ele encerra os eventos pendentes; uma cura pendente cura na hora, com a
  mensagem 3003. Depois agenda a sua própria cura para 7 dias e aplica a linha `nível − 1` de `gRadiationEffectPenalties`:
  bônus em ST, PE, EN, CH, IN, AG, na taxa de cura e o dano em HP. A mensagem é 1000 + nível − 1.
  - O nível 1 só mostra a mensagem, porque a linha 0 é toda zero.
  - Um atributo primário abaixo de 1, ou HP zerado, mata o dude (mensagem 1006). A prévia avisa "doença por radiação"
    e reinicia.
- A penalidade em vigor é a da cura que está na fila, então ela não fica salva à parte. A taxa de cura fica no mínimo 0,
  e o descanso "até curar" recusa quando ela é 0.
- O relógio da fila acompanha o `AdvanceTime`. A meia-noite que cair durante um combate é processada no passo seguinte
  de exploração.

**Tratamento** (PROs fixados por tamanho e SHA-256, iguais na RPU e no Vanilla; [WorldDrugs.cs](../../src/Runtime/WorldDrugs.cs)):

| Remédio | PID | Agora | Depois |
|---|---:|---|---|
| RadAway | 48 | −25 rads (stat 37) | −50 em 120 min, −75 em 240 min |
| Rad-X | 109 | +50% de resistência (stat 31) | −25% em 1440 min, −25% em 2880 min |

- Os efeitos usam o `critterAdjustRadiation` e o bônus de stat. O log mostra o `item.msg` 1 ou 2 com o nome do
  `stat.msg`, ou "Nothing happens." (10) quando o efeito imediato não muda nada.
- Nas Toxic Caves da RPU há Rad-X no armário das botas (23712/e0), RadAway na caixa 17248/e1, e os dois no armário
  19287/e2.
- Os dois remédios entram pela bolsa, fora de combate.

**Checkpoint v14.**
- O bloco opcional `Combat.RadiationSickness` guarda a marca de irradiado, a fila de eventos e o relógio, quando ele
  difere do do jogo. A carga exige no máximo um evento de dano (até 18 h) e uma cura (até 7 dias), com níveis 1–6, e o
  dano pior que a cura.
- `Drugs.Events` aceita os eventos do RadAway e do Rad-X, e o bônus do Rad-X é recalculado pelas reversões pendentes.
- `Combat.Radiation` deixou de exigir uma caverna de Klamath, porque os rads agora são uma estatística geral.
- O RadAway e o Rad-X consumidos passam na validação de itens consumidos.

**Diferenças para o CE.**
- **Vício do RadAway:** entrou na fatia 30 (seção 35).
- **Contador Geiger:** as mensagens 1008 e 1009 ficam de fora, porque nenhum mapa da campanha atual tem o item (seção 36).
- **Teste de morte:** usa o SPECIAL efetivo sem a trava de 1–10. O CE usa o atributo-base com traços.
- **Combate:** os remédios de radiação entraram na fatia 31 (seção 36).

**Verificação.**
- **Self-test:** 4 grupos novos (`RadiationTests`, 730 no total):
  - níveis e tabelas;
  - a checagem de meia-noite com 450 rads e EN falha até o nível 4, que tira 2 de ST, 1 de EN e 2 de AG, 5 de HP e 5 da
    taxa de cura. A cura vem 7 dias depois, e tudo passa pelo save/load;
  - um teste de EN aprovado não agenda nada, e um nível pior cura o anterior antes de aplicar;
  - a morte com 1200 rads;
  - quatro filas forjadas recusadas.
- **`--klamath-travel-report` da RPU** (`KLAMATH_TRAVEL_OK`, 112 save/loads), em cópias da rota real:
  - **Rad-X do armário das botas:** a resistência passou de 10% a 60%, com "You gained 50 Radiation Resistance.". Depois
    caiu a 35% em 24 h e a 10% em 48 h, e cada etapa voltou igual depois do save/load.
  - **RadAway da caixa da e1:** com uma dose de fixture de 200 rads, foi de 201 para 176, 126 e 51 rads.
- O relatório também passou no Vanilla, e o `--klamath-talk-report` passou nos dois.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[RadiationTests.cs](../../tools/TempleInspector/RadiationTests.cs)
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 35. Fatia 30 — vício do RadAway

**Fontes.** Os valores são conteúdo e vêm da instalação RPU (iguais no Vanilla):
- **PRO do RadAway** (PID 48): chance de vício 10, efeito de abstinência 57 (o perk) e atraso de 14400 minutos;
- **GVAR 25:** `GVAR_RADAWAY_ADDICT`, do `vault13.gam`;
- **Mensagens:** `perk.msg` 1158 ("You feel nauseous.") e `item.msg` 3 ("You feel better.").

As regras são do motor (`item.cc` do fallout2-ce): `_item_d_take_drug`, `_item_wd_clear_all`, `withdrawalEventProcess`,
`performWithdrawalStart/End`. A linha 57 de `gPerkDescriptions` (stat 31, −20) já estava igual em
[Perks.cs](../../src/Runtime/Perks.cs). [WorldRadAwayAddiction.cs](../../src/Runtime/WorldRadAwayAddiction.cs)

- **Ao tomar RadAway:**
  1. Uma abstinência pendente reinicia antes dos efeitos. Se estava em curso, ela termina (mensagem 3) e volta a começar
     depois do atraso. A nova dose não sorteia de novo.
  2. Os efeitos de rads acontecem (seção 34).
  3. Se o dude ainda não está viciado, rola `random(1, 100)` contra a chance: 10, dobrada com Chem Reliant, pela metade
     com Chem Resistant e de novo pela metade com Flower Child. Se viciar, o GVAR 25 vai a 1 e a abstinência é agendada
     para depois do atraso.
- **Início da abstinência:** aplica o perk 57 (−20 na resistência à radiação) e mostra a descrição dele. O fim fica para
  10080 minutos depois, pela metade com Chem Reliant e de novo pela metade com Flower Child.
- **Fim da abstinência:** o efeito sai, aparece a mensagem 3 e o GVAR 25 volta a 0.
- **GVAR 25 para os scripts:** sai do estado do vício, como as globais da gosma. Nenhum script de Klamath o lê ou grava.

**Checkpoint v14.** O `Drugs` ganhou os campos opcionais `RadAwayAddicted` e `Withdrawal`. A carga exige o vício
exatamente enquanto há abstinência na fila: o início até 14400 minutos e o fim até 10080 minutos.

**Diferenças para o CE.**
- O indicador de vício do HUD (`DUDE_STATE_ADDICTED`) e o perk na ficha de personagem não aparecem.
- O vício só vale para o dude, e os outros vícios do jogo não estão modelados.

**Verificação.**
- **Self-test:** novo grupo de carga do vício, 731 no total. Ele aceita o início e a abstinência com −20, e recusa
  quatro saves forjados: vício sem fila, fila sem vício e os dois prazos estourados.
- **`--klamath-travel-report` da RPU** (`KLAMATH_TRAVEL_OK`, 114 save/loads), com os dois RadAway originais da caixa
  17248/e1:
  - o sorteio 5 viciou, e o GVAR 25 foi a 1;
  - depois de 14400 minutos, veio "You feel nauseous.", e a resistência caiu de 10% para 0%;
  - a segunda dose encerrou a abstinência ("You feel better."), sem novo sorteio, e a reagendou;
  - a abstinência reiniciada terminou depois de 10080 minutos, com o GVAR 25 em 0;
  - cada etapa passou pelo save/load.
- O relatório também passou no Vanilla, e o `--klamath-talk-report` passou nos dois.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[RadiationTests.cs](../../tools/TempleInspector/RadiationTests.cs)
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 36. Fatia 31 — remédios de radiação em combate; contador Geiger adiado

**RadAway e Rad-X em combate** (regras do motor, CE `_item_d_take_drug` pelo inventário):
- O combate ganhou a ação `UseRadiationDrug` (PID 48 ou 109). Ela segue o Healing Powder: custa abrir o inventário, e
  é grátis com ele aberto. A luta conta as doses carregadas (`RadAwayDoses`, `RadXDoses`).
  [CombatSession.cs](../../src/Runtime/Combat/CombatSession.cs)
- **Rad-X:** soma +50 na hora à resistência que a luta usa (`PlayerRadiationResistanceBonus`). A mordida do Golden Gecko
  passa a ler essa resistência a cada acerto (`FightRadiationResistance`).
  [WorldKlamathGeckos.cs](../../src/Runtime/WorldKlamathGeckos.cs)
- **RadAway:** o sorteio do vício acontece na hora da dose, com o gerador da luta. Se o dude já está viciado, não há
  sorteio. O resultado fica registrado no log (`RadiationDrugUsed.AddictionRoll`).
- **Ao fechar a luta:** a validação exige as unidades carregadas. Depois, as mordidas e os remédios entram no mundo na
  ordem do log (`SettleFightRadiation`): o remédio é consumido, com os efeitos imediatos e atrasados no relógio da dose,
  e o vício repete o sorteio registrado. [WorldRadiation.cs](../../src/Runtime/WorldRadiation.cs)
- **Prévia:** usar o RadAway ou o Rad-X pela bolsa, durante o combate, executa a ação.
  [PlayerBagPreview.cs](../../src/Preview/PlayerBagPreview.cs)

**Contador Geiger.** Nenhum mapa da campanha atual tem um Geiger (PIDs 52 e 207), nem na RPU nem no Vanilla:
- os mapas 3, 4, 5, 35 e 126 e os de Klamath (9–14, 48) foram varridos, inclusive os inventários;
- os "52" dos scripts das caixas de Klamath são índices de arrays do sfall, não PIDs.

As regras do CE são: cargas, troca de PID ao ligar, consumo a cada 3000 ticks e as mensagens 1008/1009 só com o
contador ligado numa das mãos. Elas ficam para quando entrar um mapa que tenha o item. Sem ele, o recurso só seria
verificável com teste sintético.

**Diferenças para o CE.**
- O log do combate na prévia não mostra a linha do remédio. As mensagens aparecem quando a luta é aplicada.
- Uma meia-noite que caia durante a luta continua sendo processada no passo seguinte de exploração (seção 34).

**Verificação.**
- **Self-test:** um grupo novo, 732 no total, cobre:
  - o custo de abrir o inventário e os remédios grátis com ele aberto;
  - o +50 do Rad-X;
  - o sorteio do vício só quando o dude não está viciado;
  - a recusa de liquidar doses que o dude não carrega.
- **`--klamath-travel-report` da RPU** (`KLAMATH_TRAVEL_OK`, 116 save/loads), num fork antes da luta com o Sentry da e2:
  - o dude pegou um RadAway e um Rad-X originais do armário 19287/e2 e os tomou durante a luta, com o sorteio do vício
    forçado em 5;
  - depois de vencer, a resistência ficou em 60% (antes, 10%), as duas unidades foram consumidas e o vício entrou com a
    abstinência na fila;
  - tudo passou pelo save/load.
- O relatório também passou no Vanilla, e o `--klamath-talk-report` passou nos dois.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[RadiationTests.cs](../../tools/TempleInspector/RadiationTests.cs)
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 37. Fatia 32 — os geckos andando pelas cavernas

- **Passeio.** O `critter_p_proc` dos geckos fixados (seção 20) ataca o dude que vê, e esse encontro o remake já
  abre. Se não vê, cada chamada sorteia `random(0, 200) == 1` no `zcgecko` (@554) ou `random(0, 2000) == 1` no
  `zclgecko` (@514). No acerto, o gecko anda até `tile_num_in_direction(hex, random(0, 5), random(3, 7))`, sem
  temporizador.
- O passeio roda no mesmo ritmo dos moradores (`AdvanceKlamathAmbient`: um script de critter por tick de fundo, fora de
  combate e de diálogo). Antes, esse laço parava nos mapas sem moradores; agora também roda nas cavernas. O caminho é o
  `WalkCritterTo`, e a posição final fica salva como sobrevivente.
  [WorldKlamathAmbient.cs](../../src/Runtime/WorldKlamathAmbient.cs)
- **`pickup_p_proc`** (atacar quem furta). Ele roda depois de um furto pego com pelo menos um item levado. Os 27
  geckos das Toxic Caves e das Trapping Caves não carregam nada nos MAPs RPU, então o ramo não é alcançável. A flag
  `CRITTER_NO_STEAL` não está ligada na RPU (0x40), mas está nos PIDs 0x10000F0 e 0x10000F1 do Vanilla.
- **`damage_p_proc`** (atacar quem bateu) já é o comportamento do combate.

**Diferenças para o CE.**
- Furtar de um gecko recusa como fonte não verificada, porque o `zcgecko` e o `zclgecko` não estão entre os programas
  do Skilldex. O CE abre a janela de furto vazia.
- A ordem dos sorteios entre moradores e geckos segue a lista do MAP por grupo, não a ordem exata de
  `_script_chk_critters`.

**Verificação.**
- `--klamath-travel-report` da RPU (`KLAMATH_TRAVEL_OK`, 118 save/loads). Um dude parado na entrada esperou 120 s em
  cada caverna:
  - **Trapping Caves:** 3 dos 13 geckos andaram (2 `zcgecko` e 1 `zclgecko`);
  - **Toxic Caves:** 7 dos 14 andaram (todos `zcgecko`), e 6 terminaram fora do hex de partida;
  - todos ficaram na sua elevação, ninguém morreu, nenhuma luta abriu, e as posições voltaram iguais depois do save/load.
- O relatório também passou no Vanilla. O `--klamath-talk-report` passou nos dois, e o self-test passou com 732 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 38. Fatia 33 — os escorpiões da Grazing: passeio e cauda

[WorldKlamathScorpions.cs](../../src/Runtime/WorldKlamathScorpions.cs)

- **Cauda no cadáver.** O `destroy_p_proc` das duas cópias RPU (`kcscorp` @812, `kcscorpa` @690) cria um item no
  inventário do corpo: a Small Scorpion Tail (PID 591) para os PIDs 0x1000005 e 0x1000163, e a Scorpion Tail (PID 92)
  para os outros. Depois soma 1 ao MVAR 5. Os sete escorpiões da Grazing são 0x1000005, então cada corpo recebe uma 591.
  - A cauda sempre sai, então a carga a recria a partir de cada cadáver, sem recibo no checkpoint.
  - O que o jogador pegou do corpo espera essa recriação, como os pelts dos geckos (`GrazingScorpionSource` no
    `bodyLoot`).
- **Passeio.** O `timed_event_p_proc` do `kcscorp` (@1420) é o passeio do `zclrat`: o primeiro evento vem 1–5 s depois
  do `map_enter_p_proc`, e depois um passo de 1–3 hexes a cada 3–5 s, enquanto a var 0 do programa for 0. O
  `critter_p_proc` põe a var 0 em 1 quando o escorpião vê o dude (e ataca) e em 0 quando não vê. O `WorldWander` faz
  esse passeio e pula o passo enquanto o escorpião vê o dude.
- **Correção.** O PID 0x1000005 é o mesmo do radscorpion do Templo, que está em `EncounterPids`. Por isso, antes desta
  fatia, os sete escorpiões já andavam com os temporizadores do Templo. O `kcscorpa` não tem `timed_event_p_proc`, então
  agora o escorpião dele fica parado (`GrazingStill`).

- **GVAR 188** (`GVAR_DUNTON_DEAD`, `vault13.gam`). Sete scripts de Klamath o leem, e a projeção dos Duntons também
  ([WorldKlamathGrazing.cs](../../src/Runtime/WorldKlamathGrazing.cs)). Nenhum script de Klamath o grava: os "188" do
  `kcdunton` são valores de uma tabela de reação. Dentro do KLA-001 ele fica sempre em 0.

**Diferenças para o CE.** A var 0 não é guardada; o remake decide pela visão no momento do passo. A iluminação sazonal
do `klagraz` continua de fora.

**Verificação.**
- **`--klamath-talk-report` da RPU** (`KLAMATH_TALK_OK`, 70 save/loads), na missão do Torr:
  - **passeio:** num fork na chegada, em 30 s, os 6 escorpiões do `kcscorp` ganharam temporizador e andaram, e o do
    `kcscorpa` ficou parado. As posições voltaram iguais depois do save/load;
  - **caudas:** depois das sete mortes em combate, cada corpo tinha uma cauda PID 591. O dude pegou uma, e o save/load
    manteve uma na bolsa, nenhuma no corpo saqueado e uma em cada um dos outros seis.
- O `--klamath-travel-report` passou na RPU e no Vanilla, assim como o `--klamath-talk-report` do Vanilla. O self-test
  passou com 732 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 39. Fatia 34 — itens soltos no chão e o alambique do Whiskey Bob

**Itens soltos do MAP** (extensão do roteamento de itens, autorizada pelo usuário em 27/11/2026)
[ItemTransferSession.cs](../../src/Runtime/ItemTransferSession.cs):
- Até aqui, a sessão de itens só tirava itens de recipientes (subtipo 1) e de cadáveres, e o remake não pegava nada
  solto no chão. Nos mapas da campanha (RPU) são 43 itens soltos:

  | Mapa | Itens soltos |
  |---|---|
  | Arroyo (4) | 1 |
  | Templo (126) | 1 (pedra) |
  | Downtown | 8 |
  | Mall | 1 |
  | Rat Caves | 27 (19 pedras) |
  | Trapping Caves | 4 (2 Firewood) |
  | Grazing | 1 |

- **Como entra.** Cada item de topo do MAP com subtipo diferente de recipiente, sem inventário e num hex válido vira o
  dono de si mesmo: uma entrada com quantidade 1.
  - A retirada usa o mesmo `TakenItem(OwnerKey, ItemKey, Quantity)`, então o formato do checkpoint não mudou e os saves
    antigos continuam válidos.
  - Esses donos ficam fora de `Containers`.
  - Item com script (SID ou índice) devolve `ScriptRequired`, como um recipiente com script.
  - Pegar exige estar no hex ou ao lado. Devolver à origem põe o item de volta no hex.
- **Mundo.** O `EffectiveObject` esconde o item quando nada dele sobra no chão (`FloorVisibility`).
  [WorldTempleSpeech.cs](../../src/Runtime/WorldTempleSpeech.cs)
- **Prévia.** O item solto entra nos objetos interativos. O clique leva o dude até ele e abre a janela de saque, e o
  item some do chão quando é pego (`RefreshFloorItems`).
  [ContainerLootPreview.cs](../../src/Preview/ContainerLootPreview.cs)
  [SceneryItemUsePreview.cs](../../src/Preview/SceneryItemUsePreview.cs)

**O alambique** ([WorldKlamathStill.cs](../../src/Runtime/WorldKlamathStill.cs)):
- O alambique fica nas Trapping Caves (hex 20131) e usa o `kstill.int` RPU (1872 bytes, SHA-256 `491A61EB…2C6F64`). O
  `use_obj_on_p_proc` dele roda pelo intérprete auditado com o item usado (`UseItemOnScenery`).
- O intérprete ganhou o `obj_being_used_with` (`0x80C0`), e o host aceita o `obj_pid` do item usado.
- **Com Firewood (PID 286) e o GVAR 198 em 1** (missão do Bob, `Node013`, que também grava o GVAR 458 com a hora): a
  lenha é consumida e o resultado depende do prazo.

  | Situação | Resultado | Mensagem |
  |---|---|---|
  | Até 24 h desde que o Bob pediu (`game_time / 36000 − GVAR 458`) | GVAR 198 = 2, +100 XP, GVAR 48 + 5, karma + 10 | 110/111 |
  | Mais de 24 h | o whisky estragou, GVAR 198 = 3 | 130 |

- **Sem a missão ativa**, nada é consumido:

  | GVAR 198 | Mensagem |
  |---|---|
  | 0 | 160 |
  | 4 | 150 |
  | outros | 140 |

  Um item que não é lenha mostra a 120.
- **Prévia.** O botão "Usar ferramenta" da bolsa vale para qualquer item enquanto houver um cenário que aceite item
  naquela elevação, e o clique no alambique roda o script.

**Diferenças para o CE.**
- O CE empilha itens no chão; os do MAP são objetos de quantidade 1, e é assim que o remake os trata.
- O teste chega às Trapping Caves por `load_map`, sem a viagem pelo mapa-múndi.

**Verificação.**
- **Self-test:** um grupo novo, 733 no total. Ele cobre o dono próprio, a exclusão de `Containers`, o `ScriptRequired`,
  a distância, a retirada única, o restore e a devolução.
- **`--klamath-talk-report` da RPU** (`KLAMATH_TALK_OK`, 78 save/loads), com a lenha pega do chão nos dois hexes
  originais:
  - **antes da missão:** a mensagem 160, e a lenha fica;
  - **na missão** (achada pela conversa do Bob até o `Node013`): +100 XP, +5 de reputação, +10 de karma e GVAR 198 = 2.
    Depois do save/load, nada voltou ao chão nem à bolsa;
  - **com o alambique cheio:** a segunda lenha dá a mensagem 140 e fica com o dude;
  - **25 h depois:** a mensagem 130 e GVAR 198 = 3.
- **Godot headless na RPU** (`KLA001_FLOOR_ITEM_OK`): em Downtown, o dude abriu as portas no caminho e pegou o PID 277
  do hex 21471 pela janela de saque. O item saiu do chão.
- Os relatórios de travessia e de conversa passaram na RPU e no Vanilla.
A `Validate-Temple` passou com 35/35 na RPU (com `KLA001_FLOOR_ITEM_OK` no `godot-klamath`) e 34/34 no Vanilla.
[ItemTransferTests.cs](../../tools/TempleInspector/ItemTransferTests.cs)
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 40. Fatia 35 — a Corvega do Mall (fora da cerca)

- **O script.** A Highwayman quebrada do Mall (cenário PID `0x20003F2`, hex 24677) usa o `kscorveg.int` RPU (1766
  bytes, SHA-256 `1FD8FF5A…0997D0D7`). O `use_p_proc` dá o item uma vez só (LVAR 0): cria o Fuel Cell Regulator
  (PID 254) no inventário do dude e entrega a mensagem 130 e 200 XP. O exame (`zamin_it`) e o reparo (perícia Repair ou o
  regulador, `repair_it`) só mostram mensagens. [WorldKlamathBoard.cs](../../src/Runtime/WorldKlamathBoard.cs)
- **No remake.** O uso entra pelo mesmo caminho do quadro de avisos (`BeginScriptUse`), com o programa fixado à parte
  no perfil (`CorvegaProgram`). A sessão de itens passou a aceitar item criado por cenário com script. Antes só critters
  criavam itens; o restore do checkpoint aceita o mesmo. [ItemGrants.cs](../../src/Runtime/ItemGrants.cs)
- **Alcance.** O carro fica do lado de fora da cerca de arame de Trapper Town. Isso aparece no render original,
  `.local/original_refs/klamall_corvega.png` (`Render-OriginalMap.ps1 -Map klamall -CenterHex 24677 -OverlayBlockers`).
  Na navegação do remake, que vem dos bloqueadores do MAP, nenhum hex ao lado do carro se liga à área alcançável:
  - nem a partir da entrada (29089);
  - nem do canto da escada das Rat Caves (13469/13470);
  - nem com todas as portas abertas.

  Os tramperos comentam isso ("Wish I could figure out how to get to that Corvega"). **Inferência:** no CE o carro
  também não é alcançável a pé no Mall. **Desconhecido:** se outro mapa ou script leva até ele.

**Verificação.** No `--klamath-travel-report` da RPU (`KLAMATH_TRAVEL_OK`, 120 save/loads), num fork da chegada ao Mall:
- o relatório confirmou que nenhum hex livre ao lado do carro é alcançável;
- como **fixture**, pôs o dude no hex 24476, ao lado do carro;
- o uso deu o regulador, a mensagem 130 e 200 XP;
- depois do save/load, um segundo uso não deu item, XP nem mensagem.

Os demais relatórios passaram na RPU e no Vanilla, e o self-test passou com 733 grupos.
A `Validate-Temple` passou com 35/35 na RPU e 34/34 no Vanilla.
[KlamathTravelReport.cs](../../tools/TempleInspector/KlamathTravelReport.cs)

## 41. Fatia 36 — a máquina de Nuka-Cola do Mall

- **Fonte.** A máquina (hex 16072/e0) usa o `zinuke.int` RPU (2312 bytes, SHA-256 `E8689069…72FBC510`). Ela roda
  nativa, fiel ao bytecode, porque o ramo do míssil anima um objeto de mapa que o subconjunto de diálogo não executa.
  As LVARs do script guardam o estado (salvas no checkpoint): 0 é o estoque e 1 é o tick da próxima reposição.
  [WorldKlamathNuka.cs](../../src/Runtime/WorldKlamathNuka.cs)
- **`map_enter_p_proc`** (@1288), a cada entrada no Mall (`RunKlamathEntry`). Quando o `game_time` passa da LVAR 1, um
  estoque abaixo de 30 vira `random(15, 30)`, e a LVAR 1 vira `game_time + 6048000 × random(1, 7)` (1 a 7 semanas). O ramo
  de preparação com `game_time < 0` nunca roda.
- **`use_obj_on_p_proc`** (@914), só com caps (PID 41). Com estoque: tira 1 do estoque e 1 cap (`item_caps_adjust`,
  pegando primeiro os caps dados por script) e mostra a mensagem 101. Depois, `do_check(Sorte)`:

  | Sorte | Agilidade | Mensagem | HP | A Nuka-Cola (PID 106) |
  |---|---|---|---|---|
  | passou | — | 102 | — | vai para a bolsa (item criado pelo cenário) |
  | falhou | passou | 104 (desvia) | — | cai 3 hexes além do dude, no sentido máquina → dude |
  | falhou | falhou | 103 ("Dooohhhh!") | −`random(1, 2)` | cai no hex do dude |

  A garrafa que cai vira item de chão criado por script (`SpawnScriptItem`) e pode ser pega. Sem estoque, a mensagem é
  a 106. Com qualquer outro item, nada acontece.
- **Prévia.** O "Usar ferramenta" da bolsa vale para a máquina, como para o alambique.
- **Alcance.** A máquina fica no fundo de Trapper Town. Só se chega lá pelos túneis das Rat Caves (seção 42); a
  primeira versão desta seção tratava isso como lacuna de navegação, o que a seção 42 corrigiu.

**Verificação.** No `--klamath-talk-report` da RPU (`KLAMATH_TALK_OK`, 79 save/loads), o dude saiu de Downtown com caps
e entrou no Mall pela saída. A reposição sorteou 22 garrafas e a próxima em 2 semanas. Como **fixture**, o dude foi
posto ao lado da máquina, sem a volta pelas Rat Caves. Com sorteios roteirizados:
- **sorte:** veio uma garrafa para a bolsa, com 1 cap a menos;
- **desvio:** a garrafa caiu no hex 16468;
- **acerto:** 2 de dano, e a garrafa caiu no hex do dude e foi pega;
- **outro item:** usar uma Nuka-Cola na máquina não fez nada;
- **save/load:** estoque, garrafas, HP e a garrafa no chão voltaram iguais;
- **máquina vazia:** a mensagem 106, sem cobrar.

Os demais relatórios passaram na RPU e no Vanilla, e o self-test passou com 733 grupos.
A `Validate-Temple` passou com 35/35 na RPU. No Vanilla, o passo `godot-prologue` caiu uma vez na luta do Smoke em Arroyo ("Smoke did not join the gecko fight"), a instabilidade já conhecida do `CheckPartyFight`; o `--prologue-test` passou nas duas rodadas seguintes.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)

## 42. Fatia 37 — o fundo de Trapper Town

Investigação da conectividade do Mall (`mall.fsx` no scratchpad, a navegação do remake com todas as portas abertas):

| Região | Hexes | De onde |
|---|---:|---|
| A | 6588 | chegada de Downtown (29089) |
| B | 2617 | máquina de Nuka-Cola (16072); é também o "canto da escada" 13469/13470 da seção 6 |

- **A fronteira.** Uma linha contínua de paredes na coluna 82 do grid separa as duas regiões: 67 hexes bloqueados
  encostam nas duas. São paredes (tipo de FID 3), como `0x300032E`–`0x3000333` (flags `A0008000`, que deixam passar
  tiro e luz mas não gente) e as `0x3000252`–`0x3000259`. Os critters não mudam o resultado.
- **A rota.** B é o fundo de Trapper Town. As escadas das Rat Caves sobem para ele: a 16748 (elevação 0) chega em 11092,
  e a 13478 (elevação 1) chega em 13470. Fato verificado: no `--klamath-travel-report` da RPU, depois de subir a 13478 o
  dude andou de 13470 até 16271, ao lado da máquina, sem posicionamento (`NukaRoute`).
- **O que não muda.** Nenhuma saída para Downtown fica em B, então a volta de lá continua `Placed`, como a seção 6
  registrava. A navegação do remake segue o `_obj_blocking_at` do CE (FID tipo 1–3 sem `NoBlock`), então não havia o que
  corrigir.
- **Corvega.** A Corvega (seção 40) não está nem em A nem em B: fica fora da cerca.

**Verificação.**
- `--klamath-travel-report` passou na RPU (`KLAMATH_TRAVEL_OK`, 120 save/loads, com a rota até a máquina) e no Vanilla.
  No Vanilla, as Rat Caves não carregam, e a rota não se aplica.
- O `--klamath-talk-report` da RPU passou, e o self-test passou com 733 grupos.
- O runtime não mudou desde a fatia 36.

## 43. Fatia 38 — a porta do Vic: armadilha e tranca

**A porta.** Fica em Downtown (hex 18048) e usa o `kivicdor.int` RPU (8364 bytes, SHA-256 `17456774…8E269A4547`); o
Vanilla não tem esse script. As mensagens vêm do `door.msg` (lista 13). É a única porta de Klamath com armadilha
armada: o MAP não guarda LVARs dela, então todas começam em 0. O protocolo de portas foi estendido com autorização do
usuário em 27/11/2026. [WorldKlamathVicDoor.cs](../../src/Runtime/WorldKlamathVicDoor.cs)

- **Por que o modelo de portas não servia.**
  - O `use_p_proc` é o do modelo (armadilha na LVAR 0, "notada" na LVAR 1).
  - Mas o `start` tranca a porta (`obj_lock`) e o `map_enter_p_proc` está vazio.
  - A tranca é a da própria porta (`obj_is_locked`), não uma LVAR.
  - O XP do arrombamento (45) sai uma vez pela LVAR 4, e o de achar a armadilha (25) pela LVAR 5.
- **Como ficou.** A porta entra no perfil por hash (`TemplateDoorProfile.VicDoorProgram`), com três campos novos no
  `TemplateDoorScript`:
  - `RelocksOnLoad`: o CE roda o `start` de todos os scripts a cada carga de mapa (`mapLoad` → `scriptsExecStartProc`),
    então a porta tranca de novo a cada entrada em Downtown e a cada load;
  - `NoticeVariable`: com ele, a armadilha armada é tratada em vez de recusada;
  - as variáveis do XP único.

  As LVARs 0, 1, 4 e 5 ficam nos locais de script salvos no checkpoint.
- **Usar a porta com a armadilha armada** (`DoorSession.Toggle` → `TrapUse`): `roll_vs_skill(Traps, 0)`.

  | Resultado | Efeito | Mensagem | LVAR |
  |---|---|---|---|
  | sucesso | nota a armadilha | 204 | 1 = 1 |
  | falha | a armadilha dispara (`Damage_Critter`): `random(10, 20)` de dano, sem armadura | 166 + dano + 167 | 0 = 1 |

  Com a armadilha desligada, a porta trancada recusa (203) e a destrancada abre.
- **Perícia Traps** (`UseTrapsOnDoor`, a ação "Armadilhas" do HUD ao lado da porta), com a armadilha armada:

  | Situação | Efeito | Mensagem |
  |---|---|---|
  | sucesso, ainda não notada | acha a armadilha (LVAR 1 = 1), +25 XP uma vez | 194 |
  | sucesso, já notada | desarma (LVAR 0 = 1) | 196 |
  | falha, ainda não notada | — | 195 |
  | falha, já notada | — | "<nome> fails to disarm the trap." (202) |
  | falha crítica | a armadilha dispara | 166 + dano + 167 |
  | armadilha desligada | — | 195 |

  Quem nota a armadilha ao usar a porta desarma direto, sem o XP de achar.
- **Lockpick.** `Unlock_Lock` a −20. O sucesso destranca e dá 45 XP uma vez (LVAR 4), contados como XP de script; a
  falha crítica emperra a fechadura.
- **Prévia.**
  - As mensagens da porta vão para o log, e uma armadilha letal reinicia.
  - A ação "Armadilhas" do HUD age na porta do Vic ao lado do dude.
  - A checagem de itens soltos não abre essa porta.

**Fica de fora.** O pé de cabra (`Pry_Door`), as ferramentas de arrombamento (PIDs 84 e 410), trancar de novo
(`Set_Lock`) e plantar uma armadilha com explosivo (`Set_Trap`).

**Verificação.**
- **`--klamath-talk-report` da RPU** (`KLAMATH_TALK_OK`, 81 save/loads), em forks de Downtown com o dude ao lado da
  porta:
  - **sorteio máximo no uso:** a armadilha disparou com 20 de dano e se gastou, e a porta continuou trancada (Locked).
    A armadilha e o HP voltaram iguais depois do save/load;
  - **sorteio mínimo no uso:** a mensagem 204, e a armadilha continuou armada;
  - **perícia Traps:** achou a armadilha (+25 XP), desarmou e, por fim, respondeu 195;
  - **Lockpick a −20:** +45 XP, destrancou e abriu;
  - **load:** a porta voltou trancada, e um segundo arrombamento não deu XP.
- **Godot headless na RPU** (`KLA001_VIC_DOOR_OK`): o dude abriu portas até a do Vic, usou a porta (notou a
  armadilha) e a ação "Armadilhas" do HUD desarmou de imediato, sem o XP de achar.
- Os relatórios de travessia passaram na RPU e no Vanilla, e o de conversa no Vanilla. O self-test passou com 733
  grupos.
A `Validate-Temple` passou com 35/35 na RPU (com `KLA001_VIC_DOOR_OK` no `godot-klamath`) e 34/34 no Vanilla.
[KlamathTalkReport.cs](../../tools/TempleInspector/KlamathTalkReport.cs)
[KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)

## 44. Encerramento do KLA-001 (27/11/2026)

O KLA-001 foi encerrado por decisão do usuário em 27/11/2026. As fatias 1–38 estão no `main`, de `a9f4b33` a `d44df18`.
As seções 6–43 trazem a verificação de cada fatia. O que ficou de fora está listado abaixo, separado entre regra de
jogo e apresentação.

### Os brâmanes de Downtown (`zcbrahmn`), lido e implementado em 01/12/2026 (ver `ai-audit-2026-11-29.md`)

São três critters em Downtown com o `zcbrahmn.int` RPU (2502 bytes, SHA-256 `0DA0050E…EFACABE2`, mensagens da lista
203).

- **`map_enter_p_proc`:**
  - na primeira carga, põe o brâmane no time 2 com o pacote de IA 6;
  - agenda **só** o `timed_event_p_proc` de `fixed_param 3`, de 0 a 1 s depois.
- **`fixed_param` 1 (passeio, `animate_move_obj_to_tile` a 1–3 hexes) e 2 (mugidos, mensagens 201–205).** Nada no
  script agenda esses dois timers. São código morto, como o `fixed_param 2` das crianças (seção 29).
- **`fixed_param` 3 (o que roda), a cada 120–300 s.** Com `random(1, 3) == 1`:
  - mostra a mensagem 206 (":: GRUNT ::") em balão;
  - cria o objeto `0x020002EC` (o esterco: "Goo", `MSTR52.FRM`, plano e sem bloqueio; o valor do script é 33555180) no hex atrás do brâmane, na direção `(rotação + 3) % 6`. Correção de 01/12/2026: esta seção dizia `0x20004EC`, que é a placa "Hall of Congress".
- **`push_p_proc`.** Se quem empurra é do grupo e passa no `do_check` de ST, o brâmane cai (animações 14, 20 e 48) e
  levanta 10–30 s depois (`fixed_param 4`, animação 37).
- **`use_obj_on_p_proc`.** Os PIDs 124, 125, 310, 311, 469 e 542 são consumidos (`rm_obj_from_inven` e `destroy`) e
  derrubam o brâmane do mesmo jeito.
- **Descrições.** Mensagens 100 e 105.

**Por que fica de fora.** O único efeito com regra de jogo é perder o item usado no brâmane. Implementar o resto exige
duas peças que o runtime não tem: cenário criado por script que persiste no checkpoint (o esterco) e um estado de
critter caído fora de combate. Fica como pendência da camada de apresentação, que está sendo alterada em outro
worktree (`CreatureModels`, `CombatViewAdapter`).

### O que mais fica de fora

| Item | Script ou origem | Tipo | Onde está descrito |
|---|---|---|---|
| Alarme de invasão e furto do estoque | `trespass`, `stuff` (MVAR 17 dos Duntons) | regra | seção 9 |
| ~~Mensagem de entrada ao pisar no gatilho~~ | `ktsmoke` (`spatial_p_proc`, mensagem 100 uma vez) | texto | feita na seção 46 |
| ~~Placas que aparecem conforme a reputação~~ | `zswsign` (`set_obj_visibility` por GVAR 1 e `beacon_rep`) | apresentação | feito na seção 46 |
| Portas e fogo animados | `csopen3`, `animfrvr` | apresentação | — |
| ~~Iluminação sazonal~~ (a mensagem de entrada do Canyon entrou na fatia 26) | `map_update_p_proc` dos mapas, `klacanyn` | apresentação | feita na seção 47 |
| ~~Balão sobre a cabeça nas falas espontâneas~~ | `float_msg` dos moradores | apresentação | feito na seção 46 |
| Estado do vício no HUD (a ficha passou a mostrar o vício na seção 46) | perk 57 | apresentação | seções 35 e 46 |
| Contador Geiger | PIDs 52 e 207, ausentes dos mapas | regra | seção 36 |
| `pickup_p_proc` dos geckos | `zcgecko` (não alcançável) | regra | seção 37 |
| Pé de cabra, ferramentas, trancar e plantar armadilha | `kivicdor` (`Pry_Door`, `Set_Lock`, `Set_Trap`) | regra | seção 43 |

**Estado final verificado na fatia 38 (`d44df18`):**
- self-test com 733 grupos;
- `--klamath-talk-report` e `--klamath-travel-report` na RPU e no Vanilla;
- `Validate-Temple.ps1` com 35/35 passos na RPU e 34/34 no Vanilla.

## 45. Criaturas e moradores 3D de Klamath (27/11/2026, depois do encerramento)

Pedido do usuário depois da integração `7aa5be1`: as criaturas 3D de Klamath ligadas ao que o KLA-001 pôs no runtime. Só
apresentação: PIDs, FIDs, scripts e diálogos não mudam. O elenco vem do `--klamath-report` na RPU (seção 2).

**Criaturas** ([KlamathCreatureCatalog.cs](../../src/Geometry/KlamathCreatureCatalog.cs)). Já tinham modelo o
radscorpion, o cão, o brâmane, os geckos e o Pig Rat. Entraram:

| PID | Criatura | Onde | Modelo |
|---|---|---|---|
| `0x0100000B` | Rat | Mall 16, Rat Caves 34, Toxic Caves 1 | `KlamathRat.glb`, rato gigante do FalloutNV34 |
| `0x0100006E` | Mole Rat | Rat Caves 2 | `KlamathMoleRat.glb`, rato-toupeira do FO4 |
| `0x01000135` | Keeng Ra'at | Rat Caves 1 | `KlamathKeengRaat.glb`, brood mother do FO4 |
| `0x01000072` | Weak Brahmin | Downtown 1, Grazing 4 | o brâmane, em escala menor |
| `0x01000071` | Tough Pig Rat | Rat Caves 4 | o Pig Rat estático, em escala maior |

- Os três roedores saem do [Export-KlamathCreaturePack.py](../../tools/Export-KlamathCreaturePack.py):
  - é o mesmo caminho do exportador dos geckos (PyNifly e as faixas HKX do `anim_fo4`, em clipes NLA);
  - cada roedor tem 10 clipes: `Idle`, `IdleCombat`, `WalkForward`, `RunForward`, `Attack1`–`3`, `Hit_React`, `Death1` e `Death2`;
  - o script não sobrescreve um arquivo que já exista em `Assets/`.
- Os tamanhos seguem os sprites: rato com cerca de meio hex, rato-toupeira com quase um e Keeng Ra'at com perto de um e meio.

**Moradores** ([KlamathNpcCatalog.cs](../../src/Geometry/KlamathNpcCatalog.cs)). Os humanos dos mapas de Klamath usam os
presets FO4 do `ChosenOne`. A roupa segue a arte do critter na RPU (`art/critters/critters.lst` pelo FID do protótipo):

| Arte | Quem | Roupa |
|---|---|---|
| `nmwarr`, `hfprim` | Sulik, Torr, o escravo da Grazing, a moça do Bathhouse | tribal (`ArroyoCameron*`) |
| `nmlthr`, `hmlthr`, `hflthr`, `nfmetl`, `nmbsnp`, `nfbrlp`, `nmbrlp` | tramperos, guardas, Smiley, mercadores (Maida, Ardin, Jenny, Sajag, Bob, Slim) | couro (`StreetWarrior_*`, novo `NpcGarmentKind.StreetWarrior`) |
| `nmpeas`, `nfpeas`, `nmbpea`, `nftrmp`, `nmlosr` | Duntons, Sally, camponeses, Aldo | túnica (`ArroyoRobe_*`) |

- Os nomeados têm rosto fixo, com presets que Arroyo não usa. Os outros variam pelo offset do objeto, sempre no preset
  do próprio sexo.
- [CreatureModels.cs](../../src/Preview/CreatureModels.cs) resolve, em ordem: a tabela de criaturas, Arroyo, Klamath e
  as túnicas.

**Fica de fora.** Nada do elenco de Klamath: os robôs, as crianças e os corpos de power armor entraram nas
subseções abaixo.

### Robôs (27/11/2026, pedido do usuário)

| PID | Robô | Onde | Modelo FO4 |
|---|---|---|---|
| `0x010000AC` | Weak Mr. Handy | Canyon | `KlamathMrHandy.glb`: `mrhandy.nif` com o propulsor `legshandythruster.nif`, esqueleto `robot` |
| `0x0100004E` | Sentry Bot Mk II | Toxic Caves | `KlamathSentryBot.glb`: `sentrybot.nif`, esqueleto `createabot` |
| `0x01000049` | Repair Bot | Rat Caves | `KlamathRepairBot.glb`: Protectron montado pelas peças (torso, pernas, braços, cabeça e garras), menor que um humano |

Os robôs do FO4 não saem pelo mesmo caminho dos bichos. O exportador ganhou três passos:
- **Encaixes genéricos.** O esqueleto nomeia os encaixes modulares de forma genérica (`Arm1|0`, `EyeArm1|2`, `C-Head`),
  mas a malha usa lado e prefixo (`LArm_1`, `MEyeArm1`, `HEAD`, `Pt_LHandTurn`). O grupo de skin vai para o encaixe
  com o mesmo nome-base e a cabeça de osso mais próxima.
- **Pose de amarração.** A pose de referência do `createabot` não é a pose em que as malhas foram amarradas. Os ossos vão
  para a pose de amarração da NIF, e os clipes continuam relativos ao repouso de cada osso.
- **Ossos sem equivalente.** Um osso da malha sem equivalente no esqueleto passa os pesos ao ancestral mais próximo
  que tenha (os `SpinBone` do Protectron vão para `C-Head`).

A morte do Sentry Bot é a pose `unconsciousidle`. A do FO4 (`deathexplosion`) quase não mexe o corpo, porque lá a
queda vem do efeito de explosão.

### Crianças (27/11/2026, pedido do usuário)

As crianças (`Child (Male)` `0x01000034` e `Child (Female)` `0x01000035`, arte `nachld`, 3 de cada em Downtown e 2 no
Mall, `kchild`) ganharam `KlamathChildMale.glb` e `KlamathChildFemale.glb`:
- **Peças:** a cabeça de criança do FO4, as mãos, a roupa `kidoutfit01`/`kidoutfit02` e o cabelo (`boyhair01`,
  `girlhair01`), no esqueleto humano.
- **Cabelo:** o do FO4 vem em tons de cinza e é tingido pelo FaceGen. O exportador grava a textura já tingida
  (`hair_color`) e usa o alfa como recorte.
- **Animações:** parado, andando e correndo (`mt/neutral`), golpes desarmados (`h2h`), reação e duas mortes. Os clipes
  ficam no lugar, sem deslocamento de raiz.
- **Tamanho:** cerca de dois terços de um adulto.
- **Alcance:** o mapeamento é por PID, então vale para essas crianças em qualquer mapa.

### Corpos de power armor do Canyon (27/11/2026, refeito em 28/11/2026, pedido do usuário)

Os dois corpos do Enclave no Canyon (`Person` `0x01000123` e `Person in strange type of armor` `0x01000124`, arte
`hanpwr`, sem script) usam `KlamathEnclavePowerArmor.glb`: a Classic Advanced Power Armor (CAPA) normal do
`F34_ClassicPowerArmor`, sem Tesla nem outros mods, sobre a armação e o esqueleto de power armor do FO4.

**Primeira versão (27/11), descartada.** Usava as mesmas peças, mas com três defeitos:
- **Variantes visíveis:** os NIFs da CAPA trazem todos os mods (bobinas Tesla, balões, olhos alternativos) com materiais
  `Alpha_*`, invisíveis até um mod do jogo trocar o material (o ESM só tem trocas para a Tesla). O exportador os
  desenhava opacos.
- **Bind errado:** no FO4 cada malha tem seu próprio bind de skin, e um mesmo NIF da CAPA prende o mesmo osso em
  lugares diferentes (a coxa esquerda em z 69 numa malha e z 94 noutra). O exportador usava um bind só, o primeiro,
  e as placas das pernas iam para o centro, formando uma placa larga diante das duas pernas.
- **Clipes de outro esqueleto:** os clipes humanos rodavam no esqueleto da armação e deslocavam as peças.

**Versão atual (28/11).**
- **Peças:** a armação (`frame.nif`) e as seis peças da CAPA (`pa_capa_body`, `helmet`, `larm`, `rarm`, `lleg`, `rleg`).
  Ficam de fora as variantes `Tesla*`, `Balloon*`, `EyeG`/`EyeS`/`EyeV` e o macacão e as mãos do piloto
  (`basesuit_reduced`, `BaseMaleHands_reduced`), pela opção `drop_shapes` do exportador.
- **Bind por malha:** com `rebind_shapes`, cada malha cujo bind difere da pose de repouso é deformada do seu bind para
  ela antes de entrar no esqueleto (26 malhas da CAPA). A opção vale só para a power armor; os robôs e as outras
  criaturas exportam como antes.
- **Material:** a carcaça usa a textura em tons de cinza da CAPA, sem a paleta preta do mod (`raw_greyscale`), que a
  achatava num preto chapado; fica grafite com bordas gastas. A textura prateada e vermelha da armação é escurecida a
  30% (`tint_shapes`) e aparece como estrutura escura nas juntas.
- **Animações:** os clipes da própria power armor (`powerarmor/animations`): `mt/posea_idle1`, `h2h/idle`,
  `mt/walkforward`, `mt/runforward`, três golpes `h2h`, `mt/hitchestfront` e as mortes `deaths/death_backward1` e
  `deaths/deathchest`. Todos os 10 clipes casam todas as faixas (109 a 110).
- **Escala:** `.0128`, altura 2,05 m, um pouco mais alta que um humano.
- **No Canyon:** os corpos aparecem caídos pelo clipe de morte (`CorpseApplied`).
- **Tamanho do arquivo:** o GLB tem 28 MB.


**Verificação.**
- Self-test com 738 grupos, dois deles novos: o catálogo das criaturas (com os robôs e as crianças) e a escalação dos moradores.
- `--klamath-test` headless na RPU:
  - `KLA001_TOWNSFOLK_MODELS_OK`: 27 humanos de Downtown com preset e roupa (Sulik e Torr tribais, Maida de couro) e as
    6 crianças com os modelos de criança;
  - `KLA001_CREATURE_MODELS_OK`: Keeng Ra'at, 34 ratos, 2 ratos-toupeira e o Repair Bot em todas as elevações das Rat
    Caves, com skin e clipes `Idle` e `Death1`;
  - o Sentry Bot com o modelo (asserção antes de `KLA001_TOXIC_SENTRY_OK`) e o Mr. Handy com o modelo, ativo e
    selecionável (asserção antes de `KLA001_CANYON_OK`).
- `Validate-Temple.ps1`: 36/36 passos na RPU (com os dois marcadores novos) e 34/34 no Vanilla.

## 46. Pendências de apresentação do KLA-001 (27/11/2026, depois do encerramento)

Pedido do usuário: tratar o que a seção 44 deixou de fora na camada de apresentação.

### Balões das falas espontâneas

As falas que os moradores soltam sozinhos (`float_msg` nos `critter_p_proc` das seções 27–29) agora aparecem também em
balão sobre a cabeça de quem falou, com a cor do código do `float_msg`. Antes iam só para o log do HUD.

- **Runtime.** `RunTownsfolkRemark` e a saída do Smiley pela caverna põem os `IntFloatEvent` do intérprete numa fila,
  `WorldSession.TakeScriptFloats` ([WorldScriptFloats.cs](../../src/Runtime/WorldScriptFloats.cs)). A fila guarda no
  máximo 32 balões, porque os relatórios headless não a esvaziam. Um reset do mundo de scripts a limpa.
- **Apresentação.** `StartCritterRuns` desenha cada balão com o `FloatingSpeechOverlay` já existente.
  - O balão de uma criatura do catálogo de Klamath fica 0,3 hex acima da altura do modelo, então o das crianças fica
    mais baixo que o de um adulto.
  - As conversas por clique já desenhavam os `float_msg` (`ShowScriptFloats`).

### O cheiro de fumaça (`ktsmoke.int`)

O `ktsmoke.int` RPU tem 320 bytes e SHA-256 `9497B3D9…3FB5B84F`. Lido por instruções, o `spatial_p_proc` é:

```
if (source_obj == dude_obj && LVAR 0 == 0) { LVAR 0 += 1; display_msg(message_str(740, 100)); }
```

- **Onde fica.** Há um único spatial em Downtown: SID `0x01000002`, hex 14690, elevação 0, raio 4. Fica numa sala com
  fogão atrás de uma porta fechada e destrancada, não na casa do Vic.
- **A mensagem.** A 100 da lista 740 é "This room smells strongly of woodsmoke."
- **Runtime.** `EnterTriggerHex` ([WorldKlamathTrigger.cs](../../src/Runtime/WorldKlamathTrigger.cs)) roda os spatials
  presos por caminho, tamanho e hash a cada hex em que o dude entra andando, como o CE faz depois de cada passo.
  - Aparece uma vez por spatial. O LVAR 0 é o local do próprio script e vai para o checkpoint junto com os outros.
  - No preview, a linha vai para o status e para o log do HUD (`StepOnTrigger`, no laço de passos de `TempleNavigation`).

### As placas de procurado (`zswsign.int`)

O `zswsign.int` RPU tem 1378 bytes e SHA-256 `851AF3B8…22728E6F7BE`. Está nas duas Wanted Signs de Downtown, nos hexes
19295 e 19343. Lido por instruções:

```
beacon_rep: var 0 = GVAR 0; if (has_trait(TRAIT_PERK, dude, 95)) var 0 *= 2; return var 0;
map_enter_p_proc: if (metarule(22, 0) == 0) {
    if (GVAR 1 >= 2 || beacon_rep() <= -500) set_obj_visibility(self, 0); else set_obj_visibility(self, 1); }
```

- **As variáveis.** No `vault13.gam`, o GVAR 0 é `GVAR_PLAYER_REPUTATION` (karma), o GVAR 1 é
  `GVAR_CHILDKILLER_REPUTATION` e o perk 95 é Karma Beacon.
- **Runtime.** [WorldKlamathSigns.cs](../../src/Runtime/WorldKlamathSigns.cs) roda isso na entrada de cada mapa
  (`RunKlamathEntry`). O `EffectiveObject` projeta a placa escondida, e o preview não a desenha.
- **Diferença para o CE.** O checkpoint não tem campo para visibilidade de cenário, e o contrato dele não foi
  alterado. Depois de um load, a placa é avaliada pelas variáveis restauradas. O resultado só diverge da última
  entrada se o karma ou o GVAR 1 mudaram com o dude parado no mapa.

### Ficha de personagem: radiação e vício

- **"Radiated" acende com radiação diferente de zero.** É o `critterGetRadiation(gDude) != 0` do
  `character_editor.cc` do CE. A radiação existe desde a fatia 29, e a dica que dizia o contrário saiu.
- **A pasta de karma mostra o vício.** Com o vício do RadAway (GVAR 25), aparecem o cabeçalho "Addictions"
  (`editor.msg` 4001/4101) e a linha do RadAway (1008/1108). É o bloco `gAddictionReputationVars` do CE, onde o
  RadAway é o índice 4.

### O que fica de fora, e por quê

- **Iluminação sazonal.** Entrou depois, na seção 47.
- **Indicador `ADDICT` no HUD.** O HUD modular não tem indicadores de estado; nem o veneno aparece lá. É peça nova de
  HUD, não pendência de Klamath.
- **`animfrvr` (fogo, fumaça e moscas).** O script só põe o sprite em `animate_forever`.
  - No 3D, o fogo já é animado (VFX do Gemini).
  - Os sprites de fumaça e moscas são suprimidos de propósito em `KlamathSceneryCatalog` (`SuppressOnly`).
- **`csopen3`.** Está em duas geladeiras de Downtown, não em portas.
  - O script fecha e destranca a geladeira na entrada e a fecha 3 s depois do uso.
  - O modelo 3D da geladeira não tem estado aberto, então não haveria nada a mostrar.
- **Brâmanes de Downtown (`zcbrahmn`).** Implementados em 01/12/2026 (balão, esterco salvo no checkpoint, bebida e exame;
  ver `ai-audit-2026-11-29.md`). Fica de fora só o `push_p_proc`.


**Verificação.**
- Self-test com 738 grupos.
- `--klamath-talk-report` na RPU:
  - as falas da `kcbgirl`, da `kcbhcust` e da `kcggcust` têm o balão com o mesmo falante (cor 8);
  - `Woodsmoke`: a linha aparece uma vez no hex 15489, não na segunda entrada e não depois do save/load;
  - `WantedSigns`: as duas placas começam escondidas. Ficam escondidas com karma −499 e GVAR 1 = 1 e aparecem com
    karma −500 ou GVAR 1 = 2. Com karma −500 continuam visíveis depois de ir ao Mall e voltar a Downtown.
- `--klamath-test` headless: antes de `KLA001_TOWNSFOLK_MODELS_OK`, o balão de um morador e o de uma criança se ancoram
  nos modelos, o da criança mais baixo, e as duas Wanted Signs estão escondidas.
- `Validate-Temple.ps1` com 36/36 passos na RPU e 34/34 no Vanilla.

## 47. Dia e noite nos mapas de Klamath (28/11/2026, pedido do usuário)

Os `map_update_p_proc` dos sete mapas de Klamath só calculam a luz. Usam apenas fluxo de controle, aritmética,
comparações, `get_month` (0x8118), `game_time_hour` (0x80F6), `elevation(dude_obj)` (0x80EC) e `set_light_level`
(0x80E9). Os scripts estão presos por tamanho e hash em `MapLight.Scripts`:

- `kladwtwn`, `klamall`, `klaratcv`, `klatoxcv`, `klatrap` e `klacanyn`, os mesmos de `KlamathEntry`;
- `klagraz`, 3250 bytes, SHA-256 `1AA8B101…7A1DB402`.

**Execução.** [WorldMapLight.cs](../../src/Runtime/WorldMapLight.cs) roda o próprio bytecode do procedimento. O
`MapLightRoutine` aceita só esses opcodes e recusa qualquer outro, então nenhum outro efeito de script roda. O
intérprete de diálogo não foi alterado.

**O que os scripts fazem (RPU, `--klamath-talk-report`, campo `MapLight`).**
- Downtown, Mall (elevação 0), Trapping Caves, Grazing e Canyon têm o mesmo ciclo:
  - meses 3–4 e 9–10:
    - a noite fica em 49;
    - das 6h01 às 6h59 o nível é `hora − 600 + 49`: sobe um ponto por minuto e passa de 100 até 108, que o CE limita à
      luz máxima;
    - das 7h às 18h fica em 100;
    - das 18h01 às 18h59 é `100 − (hora − 1800)`: desce até 41 e volta a 49 às 19h;
  - meses 5–8: o mesmo, uma hora mais cedo de manhã e mais tarde à noite (5h e 19h);
  - meses 11–2: uma hora mais tarde de manhã e mais cedo à noite (7h e 17h).
- O andar de cima do Mall, as Rat Caves e as Toxic Caves ficam sempre em 49.

**Regras do CE.** Lidas no `fallout2-ce`: `interpreter_extra.cc`, `light.cc`/`light.h` e `scripts.cc`.
- **`opSetLightLevel`.** O nível 50 é exatamente o meio da faixa (62,5%). Abaixo e acima de 50, cada metade escala a
  partir do seu limite inferior, então 49 dá 43,4% e 51 dá 81,6%.
- **`lightSetAmbientIntensity`.** Soma 65536/5 por nível de Night Vision e limita a intensidade a [1/4, 1].
- **Data e hora.** `gameTimeGetDate` e `gameTimeGetHour` dão o mês e a hora (hhmm). O jogo começa em 25 de julho, às
  8h24.
- **Frequência.** O `mapUpdateEventProcess` roda o `map_update_p_proc` a cada 600 ticks. Aqui o nível acompanha o
  minuto de jogo.

**Na cena 3D.**
- **`MapLightFactor`.** A luz que `ApplyLightingMode` calibra para cada mapa foi ajustada pelo visual do original no
  nível mais claro dele. Por isso o fator é a intensidade CE do nível atual dividida pela do nível mais claro que o
  script dá naquela elevação no ano.
  - As cavernas, sempre em 49, ficam com fator 1 e não escurecem de novo.
  - Em Downtown, à noite, o fator é 0,434.
- **`UpdateMapLight`.** Multiplica por esse fator a energia do sol e da luz ambiente
  ([KlamathDayNightPreview.cs](../../src/Preview/KlamathDayNightPreview.cs)). Fogos, lâmpadas e as fontes de luz dos
  objetos do mapa (`LightDistance`) mantêm a própria luz, como no CE, onde as fontes somam à intensidade ambiente.
- **Diferença.** O fundo da cena (`BackgroundColor`) não escurece.

**Verificação.**
- **Self-test com 739 grupos.** O grupo novo confere a data, a hora, o mapeamento do `set_light_level` e o Night Vision.
- **`--klamath-talk-report` na RPU.**
  - Os sete scripts rodam em todos os minutos de todos os meses, nas elevações 0 e 1, sem sair do subconjunto.
  - Downtown no início tem nível 100 e fator 1. Um save às 22h24 tem nível 49 e fator 0,434. As Rat Caves têm nível 49
    e fator 1.
- **`--klamath-test` (`KLA001_DAY_NIGHT_OK`).** Depois do Canyon, em Downtown, o sol e a luz ambiente seguem o fator
  da sessão. Às 22h30 estão em 0,434 da calibração, e doze horas depois voltam a 1.
- **Capturas.** `Run-QuietGodot.ps1 -Check KlamathDayNight` (`--klamath-day-night-test`), no desktop isolado, gerou
  `.local/daynight/downtown.day.png` e `downtown.night.png`. À noite, a rua e os prédios escurecem, e as áreas perto das
  fontes de luz do mapa continuam claras.

- `Validate-Temple.ps1` com 36/36 passos na RPU (com `KLA001_DAY_NIGHT_OK`) e 34/34 no Vanilla, onde os scripts de mapa não são
  as cópias RPU presas e a luz não muda.

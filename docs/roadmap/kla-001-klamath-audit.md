# KLA-001 — Klamath: auditoria multi-mapa

> **Worktree:** Claude (`agent/claude-work`), 21/11/2026. Não integrado. Fatia 1: auditoria (a9f4b33). Fatia 2: travessia (seção 6).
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
3. **Diálogos e escambo** dos mercadores (Maida, Sajag, Slim, Duntons) pelo motor do PRL-02/PRL-03.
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
  - **O canto da escada 13469/13470 do Mall** fica isolado mesmo com todas as portas abertas: é o único trecho `Placed`. Desconhecido: no jogo original pode haver outro acesso não modelado.
- **`--self-test`:** dois grupos novos, `KLA-001 ladders` e `KLA-001 Klamath travel` ([KlamathTests.cs](../../tools/TempleInspector/KlamathTests.cs)).
- **`--klamath-test`** (Godot headless, só na RPU; passo `godot-klamath` do `Validate-Temple.ps1`), marcador `KLA001_TRAVEL_OK` ([KlamathTravelPreviewChecks.cs](../../src/Preview/KlamathTravelPreviewChecks.cs)): ver a seção 7.

**Ainda não é gameplay completo:**
- a Grazing depende do diálogo do Dunton e do Torr;
- as Toxic Caves dependem do Ardin (`mark_area_known(23)`) e da área 23 no mapa-múndi;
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
- diálogos e escambo dos mercadores;
- Sulik.

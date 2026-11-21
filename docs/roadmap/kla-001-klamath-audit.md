# KLA-001 — Klamath: auditoria multi-mapa

> **Worktree:** Claude (`agent/claude-work`), 21/11/2026. Não integrado.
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
- **Rat Caves (11):** não tem exit grid. A entrada e a saída são por script (inferência: escada ou bueiro; a ligar na fatia de travessia).
- **Grazing (14):** ninguém chega lá por exit grid. O `kcdunton` e o `kctorr` fazem `load_map(14, 13)` no diálogo da missão dos brâmanes.
- **Saídas para o mapa 0** (`desert1`, tile 0): 15 hexes no Downtown e 3 nas Toxic Caves. Com destino 0/0/0, parecem saídas sem uso (inferência; o comportamento do CE nesse caso ainda não foi verificado).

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
  - Suportes das Toxic Caves: 600 cada.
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
| `0x80CF` | `tile_in_tile_rect` (só na RPU) | `ktcavn1`–`4` (suportes das Toxic Caves) |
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

1. **Travessia viva** entre os 7 mapas, com save/load:
   - generalizar `WorldEntries`, a travessia e `PrologueWorldMap`/`WorldMapTravel` para além do Downtown;
   - entrada das Rat Caves por script e `load_map` para a Grazing;
   - as entradas `Off` do `city.txt` acendem com `mark_area_known` ou por ter visitado o mapa (inferência; verificar no CE).
2. **Opcodes da tabela acima** no `IntDialogueMachine`, com testes por script.
3. **Diálogos e escambo** dos mercadores (Maida, Sajag, Slim, Duntons) pelo motor do PRL-02/PRL-03.
4. **Sulik** (`kcsulik`: `party_add` em `Node800`/`Node1100` e 500 XP em `Node915`; o sentido de cada nó ainda não foi lido). Isso destrava o inventário individual do CMP-001.

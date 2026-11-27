# FalloutRemake — Roteiro da Próxima Frente (Prólogo Completo em Arroyo, Barter & Mapa-Múndi)

> **Data do Planejamento:** 19/11/2026  
> **Base de Código Verificada:** `68cf042` (`main`, 8 worktrees sincronizadas)  
> **Pré-requisitos já concluídos:** `CONT-001`..`CONT-007`, Núcleo de Combate CE, Talking Head do Cameron (`258dd7c`) e Blocos A–F do [Backlog 16/11](../BACKLOG_MELHORIAS_2026-11-16.md) + consumíveis/Healing Powder (`619` grupos sintéticos, `26/26` no `Validate-Temple.ps1`, `16` suítes headless aprovadas).  
> **Referência Principal:** [PROJECT_STATUS.md](../PROJECT_STATUS.md) · [gameplay-combat-roadmap.md](gameplay-combat-roadmap.md)

---

## 1. Objetivo da Frente

Conectar todo o arco inicial do jogo (**Templo dos Ensaios → Aldeia de Arroyo → Jardins/Desfiladeiro → Grande Ponte → Saída para o Mapa-Múndi**) como um **prólogo jogável ponta a ponta**, adicionando os sistemas compartilhados que desbloqueiam a campanha no Ermo (**navegação multi-mapa bidirecional**, **quests de NPCs**, **Barter**, **Skilldex completo** e **esqueleto de Mapa-Múndi**).

Em paralelo, uma segunda trilha pode concluir as pendências táticas remanescentes de [parallel-work-packages.md](parallel-work-packages.md) (`SAV-002`, `COV-001` alto, `REA-001`, `CMP-001`) sem conflitar com o conteúdo de Arroyo.

---

## 2. Inventário Verificado dos Mapas do Prólogo

Dados obtidos diretamente da instalação clássica via `TempleInspector --arroyo-audit-report`:

| Mapa | Arquivo | Entidades Principais no `.map` | Situação Atual (`68cf042`) |
| :--- | :--- | :--- | :--- |
| **Map 3** | `maps/arcaves.map` | `Giant Ant` (x12), `Radscorpion` (x9), `Dumar`/Cameron (x1) | Jogável na bancada (`TemplePreview`) |
| **Map 126** | `maps/artemple.map` | `Villager` (x1) | Conectado à saída do Templo para a Vila |
| **Map 4** | `maps/arvillag.map` | `Elder` (x1), `Hakunin` (`PID 16777230`, x1), `Spore Plant` (`PID 16777232`, x2), `Brahmin` (`PID 16777226`, x4), `Villager` (`16777219` x8, `16777220` x5) | Apenas entrada, recompensa (600/300 XP) e ensaio/commit da Anciã (`CONT-007`) |
| **Map 35** | `maps/argarden.map` | `Dog`/Smoke (`PID 16777225`, x1) | Ainda não integrado à sessão |
| **Map 5** | `maps/arbridge.map` | `Mynoc` (`PID 16777231`, x1), `Villager` (x2) | Ainda não integrado à sessão |
| *Map 127* | *`maps/ardead.map`* | *`Hakunin` (x1) — estado pós-GECK* | *Fora do prólogo inicial (endgame)* |

> **Nota de rigor:** os grafos internos de diálogo e variáveis (`Node*`, `GVAR`, `LVAR` e PIDs de itens de quest) dos scripts `.int` de Hakunin, Morlis, Feargus, Jordan, Nagor, Mynoc e do poço da vila ainda não foram auditados e constituem o primeiro passo de `PRL-01` e `PRL-02`.

---

## 3. Pacotes Paralelos da Frente Principal (`PRL-01` a `PRL-05`)

### [`PRL-01`] Auditoria Multi-Mapa & Travessia Bidirecional do Prólogo (`Import` / `Runtime`)
- **Escopo:**
  - Auditar no `TempleInspector` os `.int`, `.msg` e `ExitGrid` de `maps/arvillag.map` (`Map 4`), `maps/argarden.map` (`Map 35`) e `maps/arbridge.map` (`Map 5`).
  - Generalizar [WorldEntries.cs](../../src/Runtime/WorldEntries.cs), [TempleTravel.cs](../../src/Runtime/TempleTravel.cs) e [WorldSession.cs](../../src/Runtime/WorldSession.cs) para travessia bidirecional contínua por hex de saída entre `Map 3 ↔ Map 126 ↔ Map 4 ↔ Map 35` e `Map 4 ↔ Map 5`.
  - Garantir persistência no `WorldCheckpoint` para todos os 5 mapas ativos (GVARs, LVARs, inventários, cadáveres, errantes e timers de drogas/veneno) sem duplicar recompensas de entrada.
- **Critério de saída:** Relatórios JSON de auditoria + testes sintéticos em `TempleInspector` cobrindo idas e voltas entre os 5 mapas e save/load completo.
- **Andamento (19/11, worktree Claude, não integrado):** auditoria `--prologue-script-report`, travessia viva entre os 5 mapas, `ExitStatus.WorldMap` em arbridge e save/load cobertos por testes. Ver [prl-01-02-arroyo-audit.md](prl-01-02-arroyo-audit.md).

### [`PRL-02`] Aldeões, Quests de Arroyo & Skilldex Completo (`Runtime` / `Preview`)
- **Escopo:**
  - **Map 4 (`arvillag.map`):**
    - **Hakunin:** quest das **Spore Plants** (`PID 16777232`) e preparação/uso de ervas (Xander Root / Broc Flower / Healing Powder).
    - **Morlis:** diálogo e obtenção da pedra de pederneira (*flint*).
    - **Nagor:** início da missão de resgate do cão **Smoke** no desfiladeiro.
    - **Feargus** e **Jordan:** interações sociais e treinamento corpo a corpo (atualização de skill auditada conforme script `.int`).
    - **Poço da aldeia:** reparo via perícia `Repair` e concessão de XP único.
  - **Map 35 (`argarden.map`):** localizar e escoltar/resgatar **Smoke** (`Dog`, `PID 16777225`) para concluir a missão do Nagor e coletar flora local.
  - **Map 5 (`arbridge.map`):** **Mynoc** (`PID 16777231`), melhoria da lança com o *flint* da Morlis e liberação da saída para o Ermo.
  - **Skilldex:** conectar os botões ainda desabilitados em `OpenHudSkilldex()` ([ModularHudActions.cs](../../src/Preview/ModularHudActions.cs#L153-L176)), priorizando `HudRepair` (poço), `HudSteal` (furto em NPCs/contêineres) e `HudScience`. *(Observação: `HudSneak` já está conectado desde o Bloco B.)*
  - **Motor de Diálogo:** generalizar a base de [TalkingHeadView.cs](../../src/Preview/TalkingHeadView.cs) e [TempleSpeechWindow.cs](../../src/Preview/TempleSpeechWindow.cs) para múltiplos NPCs (Talking Head quando houver arte/ACM/LIP e janela clássica de diálogo nos demais).
- **Critério de saída:** Todas as quests do prólogo concluíveis via sessão viva, validadas por testes sintéticos de script/estado e testes headless por NPC/quest.
- **Andamento (19/11, worktree Claude, não integrado):** poço (`Repair`, 100 XP) e treino de Jordan (+10 Armas brancas) concluíveis na sessão viva; Skilldex `Reparos` ativo; `ClassicDialogueWindow` como semente do motor. motor de diálogo por INT limitado roda Morlis, Nagor e Mynoc (cadeia da pederneira/lança afiada verificada nos dados reais); resgate do Smoke concluível (cão entra no grupo em argarden, volta à vila, Nagor paga 100 XP); Hakunin dá a missão das plantas e Lucas treina Desarmado pelo mesmo motor; as Spore Plants são combatidas na vila (imóveis, alcance 2) e Hakunin paga 2 Healing Powder. Skilldex `Ciência` e `Furtar` ativos com as regras do fallout2-ce. Ervas de argarden (colhíveis, renascem a cada 24 h), preparo de pós por Hakunin e troca de 3 pós com Morlis concluíveis. Plantar itens no alvo, combate com a aldeia após um flagrante (`critter_p_proc`/`damage_p_proc`/`destroy_p_proc` verificados, críticos passivos) e os geckos de argarden (`Make_Geckos`/ACGecko) também rodam na sessão. A fuga dos aldeões, a recusa ao Nagor (`Kill_Brat` em argarden), a pele de gecko (inerte até existir o perk 73) e explosivos contra aldeões também rodam na sessão. A Anciã roda o próprio `ahelder.int` inteiro (todos os nós do prólogo) e, como Hakunin, fala pelo Talking Head com voz. Pendências restantes são só de apresentação (corridas, passeio, cão seguindo) e do sistema de explosão do CE — ver [prl-01-02-arroyo-audit.md](prl-01-02-arroyo-audit.md).

### [`PRL-03`] Sistema de Barter & Economia Básica (`Runtime` / `Preview`)
- **Escopo:**
  - Implementar as regras de troca do CE no domínio C#: avaliação de valor por perícia `Barter` + perk `Salesman` ([Perks.cs](../../src/Runtime/Perks.cs#L256)), mesas de oferta de ambos os lados, saldo em Caps e confirmação atômica respeitando `CarryWeight`.
  - Conectar o botão `Barter` já existente no chrome da janela de diálogo ([TempleSpeechWindow.cs](../../src/Preview/TempleSpeechWindow.cs#L36-L68)) a uma janela clássica funcional.
- **Critério de saída:** Trocas completas em memória e em UI headless sem duplicação/perda de itens ou violação de peso.

### [`PRL-04`] Cenário 3D, Criaturas e Áudio do Exterior de Arroyo (`Assets` / `Preview`)
- **Escopo:**
  - Mapear modelos 3D faltantes para tendas tribais, fogueiras, poço, cercas e ponte em `arvillag.map`, `argarden.map` e `arbridge.map`.
  - Integrar pelo pipeline FO4→Godot os modelos/animações de **`Brahmin`**, **`Spore Plant`** e **`Dog`**.
  - Plugar a trilha ambiente clássica (ACM decodificado) e efeitos sonoros de terreno externo no `GameAudioPlayer`.
- **Regra obrigatória:** Nunca alterar, remover ou regenerar `.glb` / `.import` já existentes em `Assets/` sem instrução explícita.
- **Fonte de Assets — Fallout: Vault 13 ([Nexus Mods #85307](https://www.nexusmods.com/fallout4/mods/85307?tab=description)):** Extraído em `D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data\` e catalogado em [docs/assets/vault13-asset-catalog.md](../assets/vault13-asset-catalog.md). **Tier 1 (Arroyo & Escolhido)** já convertido e integrado (`Assets/Arroyo/Vault13/` + `Assets/Characters/Garments/`: Poço de Arroyo `ShadyS_Well`, Traje Vault 13 normal e armadurado M/F, Street Warrior M/F, vasos/almofariz e flora/cactos clássicos). **TO-DO (Tier 2 — Klamath/Den/NCR/Vault 13):** importar armas clássicas (10mm Pistol/SMG, Rangemaster, Deagle), `FOLON_PigRat`, kits Shady Sands/Junktown/Ranch, veículos e Pip-Boy 2000 conforme os mapas futuros entrarem em produção.

### [`PRL-05`] Portão para a Fase 3: Esqueleto do Mapa-Múndi (`Import` / `Runtime` / `Preview`)
- **Escopo:**
  - Ao cruzar a saída oeste de `Map 5` (`arbridge.map`), abrir a primeira versão navegável do **Mapa-Múndi** (grid global com Arroyo descoberto e Klamath como destino inicial).
  - Avançar o relógio global proporcionalmente à marcha entre quadrantes — garantindo processamento de filas temporizadas (`WorldDrugs`, veneno, cura natural).
- **Critério de saída:** Saída da Ponte → transição para Mapa-Múndi → entrada em destino (ou retorno a Arroyo) persistidos no checkpoint.

---

## 4. Trilha Paralela Opcional — Pendências Táticas de [docs/roadmap/](gameplay-combat-roadmap.md)

Estes itens permanecem independentes da narrativa de Arroyo e podem avançar sem conflito de arquivos:
1. **`SAV-002` — *Movement Undo* (`Z`):** cancelar deslocamento em combate recuperando AP quando não houve ataque, armadilha acionada ou novo inimigo revelado.
2. **`COV-001` — Cobertura de Fontes Altas/Quinas:** concluir o produtor real para árvores/troncos em `artemple.map`/`arvillag.map` + percepção 3D.
3. **`REA-001` — Overwatch & Ataques de Reação:** reservar AP no fim do turno para disparo reativo no cone vigiado.
4. **`CMP-001` — Base de Grupo (*Full Party Control*):** estrutura de aliados controláveis manualmente e inventário individual (testável com **Smoke** ou fixture antes de Sulik/Vic em Klamath).
   - **Andamento (21/11, worktree Claude, não integrado):** 1ª fatia com o Smoke no argarden: aliado do time 0 jogado à mão em combate, resultado e morte (`destroy_p_proc` do `acdog`) persistidos. Inventário individual, modo autônomo e foco de câmera ficam para as próximas fatias. Ver [cmp-001-party-control.md](cmp-001-party-control.md).
   - **Depende de Klamath:** o inventário individual espera o Sulik (`kcsulik`, único `party_add` de Klamath). O Vic não entra no grupo em Klamath ([kla-001-klamath-audit.md](kla-001-klamath-audit.md)).
5. **`KLA-001` — Klamath: encerrado em 27/11/2026 no `main` (fatias 1–38, `a9f4b33`..`d44df18`).** As pendências de regra e de apresentação estão na seção 44 da auditoria. Registro original (21/11, worktree Claude): `--klamath-report` cobre os 7 mapas (9–14, 48), as entradas do `city.txt`, o grafo de saídas, o elenco, o escambo, o grupo e os 14 opcodes que faltam ao interpretador. Próxima fatia: travessia viva. Ver [kla-001-klamath-audit.md](kla-001-klamath-audit.md).

---

## 5. Distribuição Sugerida entre Worktrees

| Worktree | Pacotes Atribuídos | Arquivos Principais |
| :--- | :--- | :--- |
| **`Claude`** (`D:/Dev/FalloutRemakeClaude`) | `PRL-01` + `PRL-02` | `TempleInspector` (auditorias `.int`), `WorldEntries`, `WorldSession`, quests de Arroyo, `Skilldex` (`Repair`/`Steal`/`Science`) |
| **`Codex`** (`D:/Dev/FalloutRemakeCodex`) | `PRL-03` + `PRL-05` *(ou Trilha Tática `SAV-002`/`REA-001`)* | `Runtime/Barter*`, `Runtime/WorldMap*`, `CombatSession` (se tática) |
| **`Gemini`** (`D:/Dev/FalloutRemakeGemini`) | `PRL-04` + UIs de `PRL-03`/`PRL-05` | `Preview/` (cenário Arroyo/Bridge/Garden, atores Brahmin/Spore Plant/Dog, janela Barter/WorldMap, áudio ambiente) |
| **`Integracao`** (`D:/Dev/FalloutRemakeIntegracao`) | Fechamento de marcos | Merge, `--self-test`, `Validate-Temple.ps1`, `--e2e-test` estendido, sincronização completa das 8 worktrees, `PROJECT_STATUS.md` e Notion |

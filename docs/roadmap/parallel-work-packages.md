# FalloutRemake — Backlog Decomposto de Pacotes de Trabalho Paralelo

> **Status:** Catálogo Operacional de Tarefas e Contratos (Atualizado em 02/11/2026)  
> **Data de Elaboração:** 28 de Outubro de 2026  
> **Autor da Análise:** Gemini Flash 3.8 (Agente Solo)  
> **Base de Código:** Commit `fe99d18` (`codex/arroyo-elder-entry-audit`)  
> **Documento Principal:** [gameplay-combat-roadmap.md](file:///D:/Dev/FalloutRemake/docs/roadmap/gameplay-combat-roadmap.md)  
> **Guia de Governança Paralela:** [parallel-agent-workflow.md](file:///D:/Dev/FalloutRemake/docs/development/parallel-agent-workflow.md)

---

## 1. Visão Geral e Modelo de Paralelismo

O backlog do **FalloutRemake** é decomposto em **Pacotes de Trabalho (Work Packages)** altamente delimitados e testáveis. A arquitetura desacoplada do projeto (onde a lógica de domínio reside em C# puro e a apresentação gráfica reside no Godot) permite que múltiplos agentes de IA (**Gemini Argon**, **Claude** e **Codex**) trabalhem simultaneamente em suas respectivas Git worktrees (`D:\Dev\FalloutRemakeGemini`, `D:\Dev\FalloutRemakeCodex`, `D:\Dev\FalloutRemakeClaude`, `D:\Dev\FalloutRemakeIntegracao`) sem colisões de escrita.

### Classificação de Paralelismo das Tarefas:
- **Independente:** Pode iniciar imediatamente sem aguardar nenhuma outra tarefa.
- **Paralelizável após contrato:** Pode ser desenvolvida em paralelo assim que uma interface ou assinatura de contrato mínima for estabilizada.
- **Sequencial:** Depende estritamente do comportamento final de uma tarefa prévia aprovada.
- **Transversal:** Afeta múltiplos módulos simultaneamente e exige coordenação rigorosa na worktree de integração.

---

## 2. Grafo Global de Dependências e Clusters Paralelos

```mermaid
flowchart TD
    subgraph FrenteA ["Frente A: Continuidade de Arroyo"]
        CONT01["CONT-001\nEnsaio Interativo Conversa Repetida\n[Concluído]"]
        CONT02["CONT-002\nAplicação de Efeitos à WorldSession\n[Concluído]"]
        CONT03["CONT-003\nPersistência Checkpoint v10\n[Concluído]"]
        CONT04["CONT-004\nValidação Headless Completa\n[Concluído]"]
        CONT05["CONT-005\nPersistência da Conversa Repetida\n[Concluído]"]
        CONT06["CONT-006\nRamos de Missão e Lembrete (Node015/007/016)\n[Concluído]"]
        CONT07["CONT-007\nRecompensa Física e Recibo v14\n[Concluído]"]
        CONT01 --> CONT02 --> CONT03 --> CONT04 --> CONT05 --> CONT06 --> CONT07
    end

    subgraph FrenteB ["Frente B: Núcleo de Combate C# Puro"]
        ARCH01["ARCH-001\nContratos de Domínio ICombatSession\n[Independente]"]
        COM01["COM-001\nEstado de Combatente & SPECIAL\n[Paralelizável após ARCH-001]"]
        ARM01["ARM-001\nParser PRO Armas/Armaduras/Munições\n[Independente]"]
        COM02["COM-002\nIniciativa & Movimento por AP\n[Sequencial de COM-001]"]
        COM03["COM-003\nAtaque Simples, DT/DR & Dano\n[Sequencial de COM-001 e ARM-001]"]
        ARCH01 --> COM01 --> COM02
        ARCH01 --> ARM01 --> COM03
        COM01 --> COM03
    end

    subgraph Convergencia ["Ponto de Integração no Godot"]
        COM04["COM-004\nPrimeira Fatia Godot (1v1 Giant Ant)\n[Sequencial de COM-02, COM-03, CONT-03]"]
    end

    subgraph Expansao ["Fases Avançadas"]
        COV01["COV-001\nCobertura Posicional Direcional"]
        AIM01["AIM-001\nTiros Mirados por Região"]
        AIM02["AIM-002\nDisparo em Rajada & Fogo Amigo"]
        REA01["REA-001\nOverwatch & Ataques de Reação"]
        UI01["UI-001\nPré-Visualização & Timeline HUD"]
        CMP01["CMP-001\nControle Direto de Companions"]
        AI01["AI-001\nUtility AI & Papéis Táticos"]
        SAV01["SAV-001\nSalvamento em Combate & Desfazer"]
    end

    CONT03 --> COM04
    COM02 --> COM04
    COM03 --> COM04

    COM04 --> COV01
    COM04 --> AIM01
    COM04 --> UI01
    COV01 --> REA01
    AIM01 --> AIM02
    UI01 --> CMP01
    AIM02 --> AI01
    CMP01 --> AI01
    COM04 --> SAV01
```

---

## 3. Catálogo Detalhado de Pacotes de Trabalho

### FRENTE A — CONTINUIDADE DAS FEATURES EXISTENTES

#### [CONT-001] Ensaio Interativo da Conversa Repetida da Anciã na UI
- **Objetivo:** Integrar à janela de consulta da Anciã em `TemplePreview` o ensaio navegável do diálogo repetido (`Node004`), auditado em `ArroyoElderRepeatAudit.cs`.
- **Requisitos Cobertos:** `NARR-001`, `UI-004`.
- **Resultado Esperado:** Jogador que concluiu o primeiro diálogo pode clicar na Anciã e navegar pelas opções 118, 119, 121, 122, 123 de `Node004`, alcançando `Node013` ou `Node999` com textos reais de `ahelder.msg`.
- **Classificação:** **Independente.** (Não depende de nenhuma tarefa de combate).
- **Arquivos Candidatos a Alteração:**
  - `src/Preview/ArroyoElderConsultationPreview.cs`
  - `src/Preview/ArroyoElderWindow.cs`
- **Novos Arquivos:** Nenhum.
- **Arquivos Compartilhados:** `src/Preview/TemplePreview.cs` (coordenação de signals).
- **Critérios de Aceitação:**
  1. A janela exibe mensagem 117 e suas opções de resposta.
  2. Opção de área 11 (mensagem 118) permanece indisponível conforme `metarule(17, 11) == 0`.
  3. Navegação encerra limpamente em `Node999`.
  4. Nenhuma mutação no mapa ativo de Arroyo ocorre neste passo.
- **Testes:** Novo método em `ArroyoElderConsultationChecks.cs` validando o fluxo repetido.
- **Complexidade:** Baixa (1–2 dias).

---

#### [CONT-002] Aplicação Controlada dos Efeitos de Diálogo à WorldSession
- **Objetivo:** Conectar transacionalmente a conclusão do diálogo da Anciã à máquina de estados viva `WorldSession`.
- **Requisitos Cobertos:** `NARR-002`, `SAV-002`.
- **Resultado Esperado:** Ao concluir o diálogo da Anciã com confirmação no HUD (`CommitElderDialogueRequested`), a `WorldSession` grava `GVAR_TALKED_TO_ELDER (531) = 1` e atualiza as variáveis locais do ator (reação e flags).
- **Classificação:** **Sequencial.** (Depende de `CONT-001`).
- **Arquivos Candidatos a Alteração:**
  - `src/Runtime/WorldSession.cs`
  - `src/Runtime/ArroyoElderStateProfile.cs`
  - `src/Preview/TemplePreview.cs`
- **Arquivos Compartilhados:** `WorldSession.cs` (método transacional dedicado).
- **Critérios de Aceitação:**
  1. O commit ocorre apenas uma vez por sessão.
  2. `GVAR_TALKED_TO_ELDER` muda de 0 para 1.
  3. Tentativa de commit com dados contraditórios ou sessão violada gera `InvalidDataException` atômica sem corromper o estado do mundo.
- **Testes:** Teste sintético em `tools/TempleInspector/ArroyoElderStateTests.cs`.
- **Complexidade:** Média (2 dias).

---

#### [CONT-003] Persistência do Diálogo da Anciã no Checkpoint (Schema v10)
- **Objetivo:** Evoluir o formato serializado `WorldCheckpoint` para a versão 10, armazenando o estado do diálogo da Anciã e garantindo migração retroativa de saves v1–v9.
- **Requisitos Cobertos:** `SAV-003`.
- **Resultado Esperado:** Checkpoint gravado retém `SavedElderState`; carregamento restaura o estado sem perder XP ou portas.
- **Classificação:** **Sequencial.** (Depende de `CONT-002`).
- **Arquivos Candidatos a Alteração:**
  - `src/Runtime/WorldCheckpoint.cs`
  - `tools/TempleInspector/CheckpointTests.cs`
- **Critérios de Aceitação:**
  1. Saves legados v1–v9 migram determinística e seguramente para v10.
  2. Arquivo excede 1 MB é recusado.
  3. `CheckpointTests` valida ida e volta (round-trip) perfeita em JSON.
- **Testes:** 10 novos casos em `CheckpointTests.cs`.
- **Complexidade:** Média (2 dias).

---

#### [CONT-005] Persistência da Conversa Repetida da Anciã na WorldSession e Checkpoint
- **Objetivo:** Permitir que a conclusão de uma conversa repetida (`Node004 → Node999` ou `Node004 → Node013 → Node999`) após o primeiro diálogo seja aplicada transacionalmente à `WorldSession`, persista em `SavedElderState` no checkpoint e seja restaurada com validação estrita de histórico de escolhas e reação acumulada.
- **Requisitos Cobertos:** `NARR-003`, `SAV-004`.
- **Resultado Esperado:** Após o primeiro diálogo aplicado (ou restaurado de checkpoint), o jogador pode realizar e aplicar conversas repetidas em `Node004`, atualizando a reação e o ajuste acumulado (`L0`, `L1`, `L3`) na `WorldSession` e salvando/restaurando o estado resultante no checkpoint.
- **Classificação:** **Sequencial.** (Depende de `CONT-003`).
- **Arquivos Candidatos a Alteração:**
  - `src/Runtime/ArroyoElderStateProfile.cs`
  - `src/Runtime/WorldSession.cs`
  - `src/Preview/ArroyoElderWindow.cs`
  - `src/Preview/ArroyoElderConsultationPreview.cs`
  - `src/Preview/ArroyoElderConsultationChecks.cs`
  - `tools/TempleInspector/ArroyoElderStateTests.cs`
  - `tools/TempleInspector/CheckpointTests.cs`
- **Critérios de Aceitação:**
  1. Conversas repetidas em `Node004` (`123` ou `121 → 17510`) podem ser aplicadas à `WorldSession` após o primeiro diálogo concluído.
  2. O validador de `ArroyoElderStateProfile` e `SavedElderState` reconhece e valida de forma determinística tanto projeções de 1º diálogo quanto projeções com conversas repetidas aplicadas, recusando adulterações.
  3. Checkpoint salva e restaura perfeitamente o estado pós-conversa repetida (incluindo redução adicional de `-20` de reação via `Node013`).
- **Complexidade:** Média (1–2 dias).

---

#### [CONT-006] Ramos de Missão e Lembrete da Anciã (`Node015`, `Node007`, `Node016` e `Node004` Pós-Missão)
- **Objetivo:** Auditar e habilitar os ramos de concessão da missão (`Node015`), lembrete (`Node007`), encerramento (`Node016`, `gsay_message` 163) e repetição pós-missão (`Node004` quando `L7 == 1`) em `scripts/ahelder.int`, com projeção auditada de `152` Caps (`PID 41`, offset `126820`), `1`x cantil de Vic (`PID 267`) e `GVAR_DEN_VIC_KNOWN (452) = 2`, recusando explicitamente `Node009` por leitura/escrita de `local_var(10)` fora dos `10` locais declarados em `scripts/scripts.lst`.
- **Requisitos Cobertos:** `NARR-004`.
- **Resultado Esperado:** Ensaio interativo, validação contra os binários reais, commit transacional em `WorldSession` (`CommitElderQuestDialogue` e `CommitElderQuestRepeatDialogue`) e persistência/restauração em `SavedElderState`.
- **Classificação:** **Sequencial.** (Depende de `CONT-005`).
- **Novos Arquivos:**
  - `src/Runtime/ArroyoElderQuestProfile.cs`
  - `tools/TempleInspector/ArroyoElderQuestAudit.cs`
- **Arquivos Alterados:**
  - `src/Runtime/ArroyoElderConsultation.cs`
  - `src/Runtime/WorldSession.cs`
  - `src/Runtime/WorldCheckpoint.cs`
  - `src/Preview/ArroyoElderWindow.cs`
  - `src/Preview/ArroyoElderConsultationPreview.cs`
  - `src/Preview/ArroyoElderConsultationChecks.cs`
  - `tools/TempleInspector/ArroyoElderAudit.cs`
  - `tools/TempleInspector/ArroyoElderSourceChecks.cs`
  - `tools/TempleInspector/ArroyoElderConsultationTests.cs`
  - `tools/TempleInspector/ArroyoElderStateTests.cs`
  - `tools/TempleInspector/CheckpointTests.cs`
- **Critérios de Aceitação:**
  1. `ArroyoElderQuestProfile.Create` valida os bytecodes de `Node007` (`15224..15762`), `Node015` (`17628..17838`) e `Node016` (`17962..18056`), os protótipos `PID 41` (`00000041.pro`) e `PID 267` (`00000267.pro`), e o inventário real da Anciã (`152`x `PID 41` em `126820` e `1`x `PID 4` em `126720`).
  2. `Node015` grava `L7 = 1`, `GVAR 452 = 2` e projeta `152` Caps + `1`x cantil `PID 267` uma única vez; `Node004` pós-missão (`L7 == 1`) substitui `119`/`121` por `120` (desabilitada por `L10` fora de faixa em `Node009`) e permite lembrete via `122 → Node007 (-10) → Node016` sem duplicar itens.
  3. Persistência e restauração completas em `SavedElderState` com testes sintéticos e validação headless aprovados.
- **Complexidade:** Média (1–2 dias).

---

#### [CONT-007] Recompensa física da Anciã e recibo v14
- **Estado:** Integrado; depende de CONT-006.
- **Contrato:** `WorldElderInventory` entrega 152 Caps originais e 1 cantil criado em uma operação de peso atômica; `ItemGrants` preserva origem e contabilidade. O recibo v14 impede duplicação em lembretes/load e permite reconstrução fora de Arroyo; saves v10–v13 projetados exigem retirada explícita.
- **Critérios verificados:** fontes Vanilla/RPU, excesso/peso desconhecido sem efeitos parciais, recibo adulterado recusado, custódia/devolução controladas, UI e save/load com COV ligado.
- **Evidências e limites:** [registro de integração](../integration-cont-007-2026-11-06.md), `ElderInventoryTests`, marcadores `ARROYO_ELDER_INVENTORY_OK` e `ARROYO_ELDER_INVENTORY_COVER_OK`. A consulta continua uma ponte explícita ao estado da sessão, sem execução geral de scripts.

### FRENTE B — NÚCLEO DE COMBATE TÁTICO MODERNIZADO

#### [ARCH-001] Definição de Contratos e Interfaces de Combate (`ICombatSession`)
- **Objetivo:** Estabelecer a interface canônica e os tipos imutáveis de dados de combate desacoplados do Godot.
- **Requisitos Cobertos:** `ARCH-001`, `COM-001`.
- **Resultado Esperado:** Declaração de `ICombatSession`, `CombatActionProposal`, `CombatActionResult`, `CombatTurnState` em C# puro.
- **Classificação:** **Independente.** (Desbloqueia todo o desenvolvimento da Frente B).
- **Novos Arquivos:**
  - `src/Runtime/Combat/ICombatSession.cs`
  - `src/Runtime/Combat/CombatContracts.cs`
- **Critérios de Aceitação:**
  1. Interface 100% C# puro (.NET 8) sem referências ao namespace `Godot`.
  2. Totalmente compatível com compilação em `TempleInspector`.
- **Testes:** Compilação limpa do projeto.
- **Complexidade:** Baixa (1 dia).

---

#### [COM-001] Modelo de Dados do Combatente e Atributos SPECIAL
- **Objetivo:** Implementar `CombatantState` e a classe completa de estatísticas derivadas a partir de `CritterPrototypeData`.
- **Requisitos Cobertos:** `COM-001`, `COM-002`.
- **Resultado Esperado:** Cálculo determinístico de MaxHP, MaxAP, AC, Sequence, Melee Damage e Resistências para qualquer criatura PRO.
- **Classificação:** **Paralelizável após contrato.** (Depende de `ARCH-001`).
- **Novos Arquivos:**
  - `src/Runtime/Combat/CombatantState.cs`
  - `src/Runtime/Combat/DerivedCombatStats.cs`
  - `tools/TempleInspector/CombatantStatsTests.cs`
- **Critérios de Aceitação:**
  1. Formiga Gigante (PID 382) deriva 6 HP, 5 AP, AC 4, Sequence 9. *(corrigido em 31/10/2026 contra o PRO original e o CE; ver `docs/combat-core-2026-10-31.md`)*
  2. Radscorpion (PID 5) deriva 10 HP, 5 AP, AC 3, Sequence 4.
  3. Jogador neutro (SPECIAL 5 em tudo) deriva 30 HP, 7 AP, AC 5, Sequence 10.
- **Testes:** 15 novos testes unitários em `TempleInspector`.
- **Complexidade:** Média (2 dias).

---

#### [ARM-001] Decodificação de Campos de Combate de Armas, Armaduras e Munições
- **Objetivo:** Estender o parser `PrototypeCatalog.cs` e criar `WeaponPrototypeData`, `ArmorPrototypeData` e `AmmoPrototypeData`.
- **Requisitos Cobertos:** `ARM-001`, `ARM-002`.
- **Resultado Esperado:** Leitura exata de min/max dano, alcance, custo de AP, rajada, DT/DR e modificadores a partir de arquivos `.pro` binários.
- **Classificação:** **Independente.** (Atua em `src/Import/` sem interferir em runtime ou preview).
- **Novos Arquivos:**
  - `src/Import/WeaponPrototypeData.cs`
  - `src/Import/ArmorPrototypeData.cs`
  - `src/Import/AmmoPrototypeData.cs`
  - `tools/TempleInspector/ItemCombatPrototypeTests.cs`
- **Arquivos Candidatos a Alteração:** `src/Import/PrototypeCatalog.cs`
- **Critérios de Aceitação:**
  1. Lança (PID 7) decodifica dano 3–10, alcance 2, custo 4 AP.
  2. Pistola 10mm (PID 8; o PID 4 é a faca) decodifica dano 5–12, alcance 25, custo 5 AP, capacidade 12.
- **Testes:** 20 testes em `ItemCombatPrototypeTests.cs`.
- **Complexidade:** Média (2–3 dias).

---

#### [COM-002] Ordem de Iniciativa e Movimentação por AP
- **Objetivo:** Implementar a máquina de turnos e o consumo de 1 AP por hexágono utilizando `HexNavigation`.
- **Requisitos Cobertos:** `COM-003`, `COM-004`.
- **Resultado Esperado:** Ordem de turnos baseada em Sequence; movimentação do combatente consome APs finitos e interrompe ao esgotar.
- **Classificação:** **Sequencial.** (Depende de `COM-001`).
- **Novos Arquivos:**
  - `src/Runtime/Combat/CombatInitiative.cs`
  - `src/Runtime/Combat/CombatMovement.cs`
  - `tools/TempleInspector/CombatTurnTests.cs`
- **Critérios de Aceitação:**
  1. Rodada ordena combatentes por Sequence decrescente.
  2. Movimentação deduz rigorosamente 1 AP por hex transitado.
  3. Movimento bloqueado se $\text{AP} < \text{Distância}$.
- **Testes:** 15 testes em `CombatTurnTests.cs`.
- **Complexidade:** Média (2 dias).

---

#### [COM-003] Resolução de Ataque Simples, DT/DR e Aplicação de Dano
- **Objetivo:** Implementar `CombatResolver` com as fórmulas clássicas de Chance de Acerto e dedução de DT/DR.
- **Requisitos Cobertos:** `COM-005`, `COM-006`.
- **Resultado Esperado:** Cálculo percentual de acerto, sorteio de dano bruto, absorção por armadura e redução de HP do alvo, com detecção de morte ao atingir 0 HP.
- **Classificação:** **Sequencial.** (Depende de `COM-001` e `ARM-001`).
- **Novos Arquivos:**
  - `src/Runtime/Combat/CombatResolver.cs`
  - `src/Runtime/Combat/DamageCalculator.cs`
  - `tools/TempleInspector/CombatDamageTests.cs`
- **Critérios de Aceitação:**
  1. Chance de acerto limitada estritamente entre 5% e 95%.
  2. Dano bruto deduz DT e reduz percentualmente por DR.
  3. Morte do alvo ao atingir 0 HP emite evento `CombatantDied`.
- **Testes:** 25 testes em `CombatDamageTests.cs`.
- **Complexidade:** Média (3 dias).

---

### PONTO DE CONVERGÊNCIA — PRIMEIRA FATIA VERTICAL NO GODOT

#### [COM-004] Primeira Fatia Vertical de Combate Integrada (1v1 Formiga Gigante)
- **Objetivo:** Integrar a máquina de combate em C# puro à cena de apresentação Godot (`TemplePreview`), concretizando o primeiro duelo jogável no Templo dos Testes.
- **Requisitos Cobertos:** `COM-007`, `UI-001`.
- **Resultado Esperado:** Jogador entra em combate na Sala 1 do Templo, troca turnos consumindo APs, mata a formiga gigante e recebe 25 XP, com encerramento limpo do modo de combate.
- **Classificação:** **Sequencial.** (Depende de `COM-002`, `COM-003` e `CONT-003`).
- **Arquivos Candidatos a Alteração:**
  - `src/Preview/TemplePreview.cs`
  - `src/Preview/PreviewHud.cs`
  - `src/Runtime/WorldSession.cs`
- **Novos Arquivos:**
  - `src/Preview/CombatViewAdapter.cs`
  - `src/Preview/CombatHudBar.cs`
- **Critérios de Aceitação:**
  1. Transição fluida de exploração para combate sem travar a câmera ou o HUD.
  2. Ataque do jogador reduz visualmente a barra de HP da formiga.
  3. Turno da formiga executa movimentação e mordida animada.
  4. Morte da formiga concede 25 XP únicos e libera o hex para caminhada.
- **Testes:** Validação in-engine headless (`tools/Validate-Temple.ps1`).
- **Complexidade:** Alta (4–5 dias).

---

### FASES AVANÇADAS — MODERNIZAÇÕES E SISTEMAS PARALELOS

| ID | Nome do Pacote de Trabalho | Pré-Requisitos | Arquivos Candidatos | Complexidade | Classificação |
| :--- | :--- | :--- | :--- | :---: | :--- |
| **COV-001** | Cobertura Posicional Direcional (opt-in WorldSession/HUD de rochas baixas integrado; produtores altos/quinas e percepção 3D pendentes) | `COM-004` | `CombatCover.cs`, `WorldCombatCover.cs`, `CombatCoverPreview.cs` | Média | Paralelizável |
| **AIM-001** | Tiros Mirados por Região Corporal (Targeted) | `COM-004` | `src/Runtime/Combat/TargetedShots.cs`, `TargetedWheel.cs` | Média | Paralelizável |
| **AIM-002** | Disparo em Rajada, Dispersão e Fogo Amigo | `AIM-001` | `src/Runtime/Combat/BurstFireResolver.cs` | Alta | Sequencial de AIM-01 |
| **REA-001** | Overwatch e Ataques de Reação | `COV-001` | `src/Runtime/Combat/OverwatchSession.cs` | Alta | Sequencial de COV-01 |
| **UI-001** | Pré-Visualização Preditiva de Ações no HUD | `COM-004` | `src/Preview/ActionPreviewOverlay.cs`, `PreviewHud.cs`| Alta | Paralelizável |
| **CMP-001** | Controle Direto de Companions (Full Party Control)| `UI-001` | `src/Runtime/Combat/PartySession.cs`, `TemplePreview.cs`| Alta | Sequencial de UI-01 |
| **AI-001** | Utility AI Tática com Papéis e Anti-Fogo Amigo | `CMP-001`, `AIM-002`| `src/Runtime/AI/UtilityAiBrain.cs`, `TacticalRoles.cs` | Alta | Sequencial |
| **SAV-001** | Salvamento em Combate e Desfazer Movimento | `COM-004` | `WorldCheckpoint.cs`, `MovementUndoStack.cs` | Média | Paralelizável |
| **QOL-001** | Suporte Integral a Gamepad e Atalhos Rápidos | `UI-001` | `src/Preview/GamepadTacticalInput.cs` | Média | Paralelizável |

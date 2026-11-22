# CMP-001 — Controle direto do grupo (*Full Party Control*)

> **Worktree:** Claude (`agent/claude-work`), 21/11/2026. Não integrado.
> **Decisão de produto:** [DEC-011](architecture-and-design-decisions.md) (controle manual por padrão). **Desenho:** [companions-and-tactical-ai.md](companions-and-tactical-ai.md).

## 1. O que a 1ª fatia entrega (fato verificado)

Hoje o único membro do grupo no prólogo é o **Smoke**: ele segue o jogador no argarden (`acdog` LVAR 0 == 1 no mapa 35). Em qualquer outro mapa, o próprio `acdog` o tira do grupo.

- **Aliado em combate:** o `CombatantState` ganha `PartyMember` e `PlayerControlled` ([CombatantState.cs](../../src/Runtime/Combat/CombatantState.cs)).
  - A fábrica `FromPartyMember` monta o combatente a partir do PRO e do HP da instância: time 0 e golpe natural.
  - A `CombatSession` recusa um membro do grupo fora do time do protagonista.
- **Turno do jogador:**
  - `CombatAi.TakeTurn` recusa turnos `PlayerControlled`.
  - `BeginNextTurn` nunca pula o turno do aliado (sem perigo próprio, um inimigo seria pulado).
  - `StartTurn`, `RefreshPerceptionAndJoiners` e `TryJoinCombatant` não dão ao aliado o próprio protagonista como perigo.
- **Ações da primeira entrega:** o aliado anda, ataca e encerra o turno. Bolsa em combate, troca de mão, mira e sair do combate ficam com o protagonista. A seção de desfazer movimento descreve a extensão posterior.
- **Entrada na luta** ([WorldParty.cs](../../src/Runtime/WorldParty.cs)):
  - `BeginCombat` acrescenta `PartyMembers()` no hex em que a apresentação desenha o Smoke (`SetFollowerHex`), se estiver livre e a até 8 hexes.
  - Senão, usa o hex livre mais próximo do protagonista (busca em largura em hexes caminháveis).
- **Resultado da luta:**
  - `CommitCombat` grava o aliado vivo como sobrevivente: HP, membros aleijados e hex, salvos no checkpoint sem mudar o formato.
  - Se ele morre, vira cadáver e roda o `destroy_p_proc` verificado do `acdog`: `GVAR 191 = 4` e, no mapa 35, `MVAR 7 = 1` (Vanilla offset 2974, RPU 994; muda só o salto).
  - A restauração aceita o cadáver e o sobrevivente do Smoke. O cadáver não soma XP.
  - `HidesObject` desenha o cadáver.
- **Apresentação:**
  - `CombatViewAdapter`: clique (mover ou atacar) e Espaço valem no turno do aliado. A IA só joga quem não é `PlayerControlled`. Aliados não são alvo.
  - O painel mostra a linha "Grupo" e "turno de Smoke (você controla)".
  - A barra modular mostra HP, AC, AP e o golpe do aliado.
  - Na barra de iniciativa, o aliado aparece com as cores do lado do jogador.
  - O corpo do Smoke fica visível no hex de combate e, depois da luta, volta a seguir a partir dali ([CritterRunPreview.cs](../../src/Preview/CritterRunPreview.cs)).

## 2. Testes

- **`--self-test`:** dois grupos novos `combat CMP-001` ([PartySessionTests.cs](../../tools/TempleInspector/PartySessionTests.cs)), 681 grupos no total.
- **`--party-report`** ([PartyReport.cs](../../tools/TempleInspector/PartyReport.cs)), com dados reais, na RPU e no Vanilla (`PARTY_REPORT_OK`):
  - o Nagor dá a missão e o Smoke se junta;
  - 1ª luta contra o Tough Lil Gecko, com o Smoke jogado à mão: a IA recusa o turno dele e as ações do protagonista são negadas; ele sobrevive e o save restaura igual;
  - 2ª luta (manual, ao lado de um Little Gecko): ele morde uma vez e espera até cair. GVAR 191 vai a 4 e MVAR 7 a 1, o cadáver é desenhado, o Smoke não dá XP e o save restaura igual.
- **`--prologue-test`** (Godot headless), marcador `CMP001_PARTY_FIGHT_OK`:
  - o gecko ataca no argarden e o Smoke entra na luta, desenhado no hex de combate;
  - `UpdateCombat` com atraso muito maior que o da IA não joga o turno dele;
  - Espaço encerra o turno; depois da luta ele é sobrevivente e volta a seguir.
  - O marcador entrou no passo `godot-prologue` do `Validate-Temple.ps1`.
- **Regressões:** `--arroyo-hostility-report` e `--prologue-dialogue-report` continuam OK na RPU e no Vanilla.

## 3. Inferências e pendências

- **Regra do remake:** abates do aliado dão zero XP ao protagonista. O campo opcional `PartyKiller` registra o autor verificado e conserva o total ao recarregar o checkpoint. O relatório `--party-report` testa um abate do Smoke e a restauração.
- **Não salvo:** o hex onde o Smoke é desenhado fora de combate. Depois de um load, a próxima luta o põe no hex livre mais próximo.
- **Próximas fatias:**
  - demais slots e loadouts para companheiros recrutáveis (seção 7 do desenho); a custódia, a arma principal e a interface fora de combate foram verificadas com aliados sintéticos;
  - modo autônomo por aliado (depende do `AI-001`);
  - foco de câmera no turno do aliado;
  - companheiros humanos: o Sulik em Klamath (`kcsulik`). O Vic não entra no grupo lá ([KLA-001](kla-001-klamath-audit.md)).

## 4. Inventário individual com aliado humano sintético

[WorldCompanionEquipment](../../src/Runtime/WorldCompanionEquipment.cs) usa a custódia de itens da sessão de mundo para transferir unidades entre o Escolhido e o aliado. A transferência verifica peso e conserva os cartuchos de caixas parciais. A mão principal exige a Força mínima da arma. O aliado entra no combate com sua arma e suas próprias caixas. O commit aplica o gasto ao pente e à bolsa correspondentes, mantendo a recuperação dos itens no cadáver quando o aliado cai.

[WorldCompanionCheckpoint](../../src/Runtime/WorldCompanionCheckpoint.cs) grava a arma principal e os cartuchos do aliado em um campo opcional do v14. A restauração verifica a identidade pelo mapa e pela regra de recrutamento fornecida pelo chamador, valida a custódia dos itens e confere o saldo de cartuchos por origem. [CompanionEquipmentTests](../../tools/TempleInspector/CompanionEquipmentTests.cs) cobre o save/load do aliado humano sintético, seu equipamento após a morte e a rejeição de bolsas adulteradas.

### Interface fora de combate

Com um aliado elegível na área e elevação atuais, o botão **Companheiros** da bolsa abre a seleção de membros e as duas listas de inventário. Entregar e recolher usam a mesma validação de carga do domínio, com confirmação de quantidade para pilhas. A lista do aliado permite equipar a mão principal e atualiza o slot ao recolher a arma de volta.

O teste Godot headless `--companion-inventory-test` usa dois aliados sintéticos e PROs lidos do RPU. Exercita o seletor, transferências nos dois sentidos, caixas parciais, a mão principal, o bloqueio durante o combate e a reabertura após restaurar um checkpoint v14.

A disponibilidade na campanha depende do recrutamento dos companheiros humanos. Os demais slots e loadouts ficam para fatias futuras.

### Desfazer movimento em combate

No turno do aliado, **Z**, **Back** e o botão **Desfazer** restauram seu último deslocamento, incluindo hex, orientação e AP. O histórico reinicia a cada turno controlado. Ataques, recargas, armadilhas, novas revelações, entradas de inimigos e reações de Overwatch bloqueiam o desfazer no turno.

O `--prologue-test` em Godot headless exercita Z e o botão com Smoke no Jardim, incluindo a posição do modelo e os AP do HUD. Os testes sintéticos cobrem o isolamento entre turnos e o bloqueio por Overwatch mesmo quando o disparo erra.

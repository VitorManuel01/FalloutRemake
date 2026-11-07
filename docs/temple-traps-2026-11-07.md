# Armadilhas de lança do Templo

07/11/2026 · worktree `D:\Dev\FalloutRemakeClaude`, branch `agent/claude-work`.

## O que o original faz

Fontes: bytecode de `scripts/atsrtrp0.int` lido com um desmontador de rascunho (nomes dos opcodes do CE), `arcaves.map` e o CE (revisão e97087b).

- **Armadilhas:** 18 scripts espaciais (`SCRIPT_TYPE_SPATIAL`), todos na elevação 1 de `arcaves.map`.
  - **`ATSrTrp0`–`E`** (14 no mapa): raio 5.
  - **`SprTrp50`–`53`:** raio 10.
- **Programa:** é o mesmo nas 18. Cada uma guarda três constantes próprias:
  - **sid:** índice do `scripts.lst` + 1, usado em `create_object_sid`;
  - **variável de mapa:** de 0 a 18, uma por armadilha, começando em 0 no MAP;
  - **origem da lança:** o tile do buraco na parede.
- **`scriptsExecSpatialProc`:** roda a cada hex que uma criatura não oculta entra, com ela como `source_obj`, para cada armadilha cujo tile seja aquele ou cujo raio o alcance. O `self_obj` é um objeto oculto no tile da armadilha.
- **`spatial_p_proc`:**
  - **Notar a armadilha:** se a distância cabe na PE e a armadilha ainda não foi encontrada (L0) nem disparada (L1), rola `do_check(PE, min(0, PE − 2 × distância))`.
    - **Teste (`statRoll`):** um d10 contra o atributo mais o modificador, sem crítico.
    - **No sucesso:** mostra "You see a raised plate." (`sprtrp0.msg` 102).
    - **Se o jogador não corre:** a armadilha fica encontrada, a caminhada para (`reg_anim_func(ANIM_CLEAR)`) e aparece a placa armada (PID `0x020005B7`).
  - **No tile da armadilha:** se ela não disparou e a sua variável de mapa está em 0, a lança dispara (`Check_Hit`). Depois L1 = 1 e a variável = 1.
- **`Check_Hit`:**
  - **Esquiva:** `do_check(AG, 0)`. Quem passa se esquiva (104), e a lança cai 3 hexes além.
  - **Acerto:** `critter_dmg(random(1, 4), 0x100 | 0x200)`, um dano fixo que ignora armadura e não anima (`actionDamage`). A lança cai no hex da vítima.
- **`use_skill_on_p_proc` na placa, com Armadilhas:** só funciona se a variável de mapa estiver em 0. Rola `roll_vs_skill(Traps, 0)` (`skillRoll`: perícia + chance de crítico, com o dado de crítico a partir do dia 1).
  - **Sucesso:** desarma (`generic.msg` 102), grava 1 na variável e dá 25 XP uma vez.
  - **Falha crítica:** dispara a lança no jogador (104).
  - **Falha:** só a mensagem 103.

## O que mudou

- **`TempleTrapProfile` (novo):**
  - **Leitura:** reúne os scripts espaciais do MAP cujo programa é `atsrtrp*` ou `sprtrp5*`.
  - **Auditoria:** confere cada procedimento (`spatial_p_proc`, `use_skill_on_p_proc`, `timed_event_p_proc`, `Missile_Fired`, `Check_Hit`) contra a forma auditada de `ATSrTrp0`, por SHA-256 dos tokens normalizados:
    - os saltos viram índices de instrução e as linhas de depuração saem;
    - só os slots de sid, de variável e de origem podem mudar, cada um com um valor só.
    - Assim a identificação vem do conteúdo, e não de offsets.
  - **Recusa:** um programa diferente é recusado. Nesse caso a prévia fica sem armadilhas e avisa (`GD.PushWarning`).
  - **Relatório:** `--temple-trap-report` lista as 18 dos dados Vanilla.
- **`WorldTraps` (novo, parcial de `WorldSession`):**
  - **`EnterTrapHex`:** roda as armadilhas do hex que o jogador acabou de entrar, fora de combate.
  - **`CanDisarmTrap`/`DisarmTrap`:** desarme a partir de um hex vizinho, parado.
  - **`Traps`:** a placa de cada armadilha.
  - **`TrapExperience`:** entra em `BaseExperience`.
  - **Lança letal:** é informada sem aplicar nada, como o veneno.
- **Checkpoint:**
  - **Campo novo:** `Traps`, opcional nos checkpoints v13–v14 (`SavedTrap`: encontrada, disparada, desarmada).
  - **Recusas:** linhas impossíveis, como desarmada sem ter sido encontrada, disparada e desarmada ao mesmo tempo, sid desconhecido, duplicata ou vetor vazio.
- **`HexWalker`:**
  - **`TakeEntered`:** devolve cada hex que a caminhada entrou.
  - **`Halt`:** para a caminhada no hex.
  - A prévia testa as armadilhas em todos os hexes, mesmo quando um quadro atravessa vários.
- **Prévia (`TrapPreview`):**
  - **Na caminhada:** mensagens, parada da caminhada e morte, que reinicia como no veneno.
  - **Placas:** marcadores provisórios hexagonais para placa armada, desarmada e disparada.
  - **Botão "Desarmar":** no HUD.
  - **Verificação headless `TRAPS_OK`.**
  - **Nas outras verificações roteirizadas:** as armadilhas ficam desligadas, como os andarilhos.

### Parte 2: combate e andarilhos

- **`CombatSession.Entered`:**
  - **A cada hex:** o movimento da luta roda as armadilhas de cada hex que alguém entra (`scriptsExecSpatialProc`), seja o jogador, uma formiga ou um radscorpion, com a PE e a AG de quem anda.
  - **Ao notar:** a caminhada para naquele hex e cobra só o AP dos hexes andados.
  - **Lança que mata:** registra `CombatantDied(trap)`, sem XP, e o turno termina.
  - **Log:** o evento `TrapTriggered` vai para o log da luta.
- **Cópia da luta:** o estado das armadilhas numa luta aberta fica numa cópia (`_fightTraps`). Ele vale para o mundo quando a luta é aplicada e some quando a luta é descartada.
- **Andarilhos (`WorldWander`):**
  - **A caminhada:** roda as armadilhas de cada hex. Se o andarilho nota uma, ele para ali.
  - **A lança:** tira o HP do sobrevivente. Se mata, deixa um corpo `DefeatedCritter` com `Trapped`, e os eventos do andarilho acabam com ele.
  - **Na prévia:** aparece uma mensagem, a placa e o corpo (`ShowWanderTraps`).
- **Checkpoint:** a marca `Trapped` é opcional nos checkpoints v13–v14. Um corpo morto por armadilha não entra na conta de XP de combate, e um corpo sem a marca continua exigindo a XP dele.

## Limitações

- **Mensagens das outras criaturas:** o CE só as mostra quando o jogador as vê. Aqui o log as mostra sempre.
- **Dano numa luta descartada:** se uma criatura leva uma lança numa luta que o jogador descarta, o dano some com a luta, como todo o resto dela.
- **Auditoria do Templo (`--temple-run-report`):** roda sem o perfil de armadilhas, então mede só o resto da campanha.
- **Corrida:** não existe na prévia. O jogador sempre anda, então notar a armadilha sempre para a caminhada.
- **Lança no chão:** o item PID 320 não é criado. Itens criados no mundo vão usar o mecanismo de concessões do CONT-007, depois da integração.
- **Animação do voo da lança (`Missile_Fired`):** não existe.
- **Placas:** são marcadores provisórios, sem a arte FRM.
- **RPU:** a integração registrou estes dados como indisponíveis (`TempleTrapDataCompatibility`). A parte 3 os audita e liga as armadilhas.
- **Conflito na integração com o Codex:** esperado e de uma linha em cada ponto. São três pontos: o record `WorldCheckpoint` (ele adicionou `ElderInventory` e o v14) e as assinaturas do construtor e do `Restore` da `WorldSession`.

## Validação

- **Testes:** 506 grupos; a parte 2 acrescenta 3 grupos em `TrapTests`:
  - **Sessão:** a parada e o AP proporcional; a lança que mata.
  - **Luta no mundo:** a parada do jogador; a placa durante a luta, que some ao descartá-la.
  - **Andarilhos:** dois hits matam a formiga, que vira um corpo marcado sem XP, e o checkpoint o aceita; um hit só a deixa com 2 HP.
- **Parte 1:** 503 grupos.
  - **Novos em `TrapTests`, 5 grupos:**
    - **Notar a armadilha:** a 3 hexes, o modificador −1 exige 4 ou menos no d10; a 2 hexes não há penalidade.
    - **Disparo:** acerto de 3 sem armadura; a armadilha só dispara uma vez; a esquiva leva a lança 3 hexes além; pisar nela depois de notá-la também dispara.
    - **Lança letal:** nada é aplicado.
    - **Desarme:** a falha mantém a armadilha armada; o sucesso dá 25 XP; a falha crítica a dispara (dia 1).
    - **Checkpoint:** guarda o estado, recusa linhas forjadas, e as armadilhas não rodam em luta.
  - **Grupos anteriores:** continuam passando com a mudança no `HexWalker`.
- **`--temple-trap-report`:** 18 armadilhas auditadas nos dados Vanilla, com variáveis de mapa de 0 a 18 e origens próprias.
- **`Validate-Temple.ps1`:** 23 passos aprovados (`.local/temple-validation-20261107-044254-48bff62e`).
  - **`TRAPS_OK`:** ao lado do hex 27895, um d10 de 1 notou 2 armadilhas ao alcance, e `sprtrp50` foi desarmada por 25 XP e gravada.

## Parte 3: armadilhas no RPU

Fonte: os 18 INT de `mods/rpu.dat` da instalação de referência, lidos sem alteração.

- **Programa:** o RPU reescreveu os 18. Todos têm 3966 bytes e a mesma forma normalizada, que passa a ser um segundo modelo auditado (`TrapRules.Rpu`). As constantes de cada armadilha são as do Vanilla: sid, variável de mapa e origem da lança.
- **Diferenças de regra:**
  - **Teste de PE (`roll_vs_stat`):** o próprio script sorteia um d100 e depois o mesmo d10 de `do_check`.
    - **Sucesso crítico:** se d100 + (LK − 5) > 95, a mensagem muda para a 100, "…It looks to be part of a trap.".
    - **Falha crítica:** existe (d100 > 95), mas não muda nada.
  - **Light Step (perk 96), no tile da armadilha:**
    - **Sorteio:** o script sempre sorteia `random(0, 1)`, mesmo para criaturas e para quem não tem o perk.
    - **Com o perk e um 1:** se for o jogador, a lança não sai, mas a armadilha conta como disparada.
- **Mapa:** `ATSrTrpC` está no tile 14122 com raio 1 (no Vanilla, 14322 com raio 5). O perfil já lê o tile e o raio do MAP.
- **Diferenças só visuais, não modeladas:**
  - as placas desarmada e disparada saem sem script;
  - a interface não trava durante o voo da lança;
  - a mensagem de XP soma o Swift Learner, o que `GainExperience` já faz.
- **Classe do Codex:** `TempleTrapDataCompatibility`, que classificava esse RPU como sem suporte, foi removida junto com os seus 3 testes. Dados que não batem com nenhum dos dois modelos continuam desligando as armadilhas, agora com o aviso "programas não auditados" no HUD.
- **Testes:** 540 grupos. Um novo em `TrapTests` cobre:
  - **Crítico ao notar:** 95 não é crítico, 96 é.
  - **O d10 continua decidindo.**
  - **Vanilla:** não sorteia o d100 e ignora o Light Step.
  - **Light Step com 1:** a lança não sai.
  - **Com 0, ou sem o perk:** a lança sai.
- **`--temple-trap-report`:** 18 armadilhas `Rpu` nos dados RPU e 18 `Vanilla` nos dados Vanilla.
- **`Validate-Temple.ps1`:** 25 passos aprovados em cada perfil.
  - **Vanilla:** `.local/temple-validation-20261107-195913-ce30eaac`, com `TRAPS_OK (Vanilla)`.
  - **RPU:** `.local/temple-validation-20261107-200421-f3640a7f`, com `TRAPS_OK (Rpu)`: 18 armadilhas, descoberta, desarme por 25 XP e checkpoint.

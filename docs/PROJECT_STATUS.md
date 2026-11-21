# Status do Projeto — FalloutRemake

> **Data da Auditoria:** 20/11/2026
> **Branch da Auditoria:** `main`
> **Bases Examinadas:** `f856cf7` (8 worktrees sincronizadas: unificação PRL-01/02 do Claude `bb4dde7` + PRL-04/Overhaul de Arroyo do Gemini `20549ed`, 651 grupos sintéticos, 28/28 passos no `Validate-Temple.ps1`)
> **Referência Operacional Obrigatória:** [AGENTS.md](../AGENTS.md)

---

## 1. Visão Geral e Escopo

O **FalloutRemake** é uma recriação pessoal e não comercial de Fallout 2 em **Godot 4.7 .NET / C#**, adotando uma apresentação isométrica 3D com iluminação e qualidade de materiais inspiradas em *Wasteland 3*, preservando as estruturas binárias e regras clássicas do motor original.

### Escopo Ativo Atual
O desenvolvimento concentra-se no prólogo:
1. **Temple of Trials (Templo dos Ensaios):**
   - Interior: `maps/arcaves.map` (Map ID 3) — Elevações 0, 1 e 2.
   - Exterior: `maps/artemple.map` (Map ID 126).
2. **Transição para a Aldeia de Arroyo:**
   - Mapa: `maps/arvillag.map` (Map ID 4) — Saída pela porta 100, concessão única de recompensa de Speech e aproximação/diálogo com a Anciã (*Elder*).

### Referência Técnica
O projeto utiliza como referência técnica as regras, tabelas binárias e opcodes do **Fallout 2 Community Engine (CE)** (revisão `e97087b`), garantindo paridade em algoritmos de linha de visão, ocupação de hexágonos, estruturas de mapas e decodificação de scripts SSL compilados (`.int`).

---

## 2. Resumo da Arquitetura e Decoupling

O código em `src/` adota uma divisão estrita entre a lógica de domínio e a camada de motor:

```text
src/
├── Import/    (36 arquivos) -> C# Puro (.NET 8). Decodificação de formatos clássicos (DAT, MAP, PRO, INT, GAM, MSG, FRM, ACM, LIP, GCD, AI) e resolução de SFX FO4.
├── Geometry/  (17 arquivos) -> C# Puro (.NET 8). Matemática de grid hex (40.000 hexes), BFS, pathfinder CE, linha reta CE, oclusão de paredes, enquadramento e cobertura composta.
├── Runtime/   (83 arquivos) -> C# Puro (.NET 8). Máquina de estados (WorldSession), combate por turnos CE desacoplado, mundo vivo, ficha/perks/descanso/medicina/drogas, checkpoints v1-v14 + slots manuais.
└── Preview/  (193 arquivos) -> Godot 4 Presentation. TemplePreview + janelas HUD/HRP, Talking Head, barra de iniciativa, fila de apresentação/áudio e runners de teste in-engine.
```

O projeto de console [tools/TempleInspector/TempleInspector.csproj](../tools/TempleInspector/TempleInspector.csproj) referencia exclusivamente `Import`, `Geometry` e `Runtime`, executando testes sintéticos sem qualquer dependência ou inicialização do Godot.

---

## 3. Matriz de Estado dos Sistemas

Para evitar falsos positivos de desenvolvimento, os subsistemas são classificados sob categorias rigorosas:

1. **Lógica de Domínio Implementada:** Classes e algoritmos de regra de negócio, parsing ou cálculos concluídos no Core C#.
2. **Lógica Coberta por Testes Sintéticos / Ensaios:** Validação algorítmica comprovada via suíte unitária de console ou ensaios desacoplados em memória.
3. **Fluxo Integrado à Sessão e Persistido:** Regra conectada ao ciclo de vida do `WorldSession` e preservada em checkpoints `v1`–`v14`.
4. **Fluxo Exercitável no Protótipo de Apresentação:** Ação que pode ser acionada interativamente na cena de teste (`TemplePreview.tscn`) por cliques ou atalhos.
5. **Gameplay Integrado de Ponta a Ponta:** Fluxo de jogo final, com loops de quest interativos, combate, diálogos cinematográficos e feedback visual completo. *(Atualmente, nenhum sistema possui status de gameplay final integrado).*

### Tabela de Classificação dos Subsistemas

| Subsistema | Classificação Real | Evidências (Arquivos / Classes) | O que está efetivamente comprovado |
| :--- | :--- | :--- | :--- |
| **Leitura de Binários Clássicos** | **Lógica de Domínio + Coberta por Testes** | [DatArchive.cs](../src/Import/DatArchive.cs), [MapDocument.cs](../src/Import/MapDocument.cs), [CritterPrototypeData.cs](../src/Import/CritterPrototypeData.cs), [WeaponPrototypeData.cs](../src/Import/WeaponPrototypeData.cs), [ArmorPrototypeData.cs](../src/Import/ArmorPrototypeData.cs), [AmmoPrototypeData.cs](../src/Import/AmmoPrototypeData.cs), [DrugPrototypeData.cs](../src/Import/DrugPrototypeData.cs), [CharacterFile.cs](../src/Import/CharacterFile.cs), [AiPacketCatalog.cs](../src/Import/AiPacketCatalog.cs), [IntProgram.cs](../src/Import/IntProgram.cs), [MapLayoutWriter.cs](../src/Import/MapLayoutWriter.cs) | Decodificação determinística de arquivos DAT, PRO (criaturas, armas, armaduras, munições, drogas), GAM, MSG, FRM, GCD (`premade/*.gcd`), `ai.txt` e opcodes INT, além de validação estrutural round-trip e detecção de corrupção via [MapLayoutWriter.cs](../src/Import/MapLayoutWriter.cs), comprovadas pelos 581 grupos de testes sintéticos. A identidade byte a byte (`SequenceEqual`) contra os binários originais de `maps/arcaves.map` e `maps/arvillag.map` é comprovada separadamente pelos relatórios CLI e pelo `Validate-Temple.ps1` via `MapLayoutWriter.Verify`. |
| **Grid Hexagonal e Pathfinding** | **Lógica de Domínio + Exercitável no Protótipo** | [FalloutGrid.cs](../src/Geometry/FalloutGrid.cs), [HexNavigation.cs](../src/Geometry/HexNavigation.cs), [OriginalPathfinder.cs](../src/Geometry/OriginalPathfinder.cs), [OriginalStraightPath.cs](../src/Geometry/OriginalStraightPath.cs) | Conversão 3D/Hex em 40.000 hexes, BFS e pathfinder do CE respeitando flags `NO_BLOCK`, `MULTIHEX`, linha de visão/tiro e elevações. |
| **Sessão e Checkpoints (v1 a v14)** | **Integrado à Sessão e Persistido** | [WorldSession.cs](../src/Runtime/WorldSession.cs), [WorldCheckpoint.cs](../src/Runtime/WorldCheckpoint.cs), [AtomicFileReplacement.cs](../src/Runtime/AtomicFileReplacement.cs) | Serialização e restauração atômica de JSON multi-mapa. Migração determinística de saves legados (`v1` a `v13`); recibo de entrega da Anciã em `SavedElderInventory` no v14. Preserva portas, itens do chão, inventário, combate, personagem, duelo, perícias/perks, munição/cargas de armas e estado de diálogo da Anciã (`SavedElderState`). |
| **Portas, Chaves e Arrombamento** | **Integrado à Sessão e Exercitável no Protótipo** | [TempleDoorAdapter.cs](../src/Runtime/TempleDoorAdapter.cs), [DoorSession.cs](../src/Runtime/DoorSession.cs) | Abertura/fechamento e arrombamento da 2ª porta concedendo 25 XP únicos (Lockpick). Abertura da porta 100 da vila via tecla `U` após resolução de Speech, duelo desarmado ou chave do corpo de Cameron. |
| **Explosivo e Destruição de Barreira** | **Integrado à Sessão e Exercitável no Protótipo** | [ExplosiveTimer.cs](../src/Runtime/ExplosiveTimer.cs), [TempleBarrierProjection.cs](../src/Runtime/TempleBarrierProjection.cs) | Posicionamento de dinamite pela interface de bolsa, relógio lógico (+1s/+10s), detonação atômica com remoção do bloqueador da barreira e passagem física liberada para a elevação 2. |
| **Inventário, Peso e Contêineres** | **Integrado à Sessão e Exercitável no Protótipo** | [ItemTransferSession.cs](../src/Runtime/ItemTransferSession.cs), [CarryWeight.cs](../src/Runtime/CarryWeight.cs), [ItemOriginRoute.cs](../src/Runtime/ItemOriginRoute.cs) | Coleta em massa ("Take All") e devolução integral ("Return All") com checagem estrita de peso por Força. Itens retornados voltam ao contêiner de origem sem duplicar. |
| **Speech do Templo (Cameron) e Partida do NPC** | **Ensaio Desacoplado com Integração Opcional à Sessão** | [TempleSpeechDraft.cs](../src/Runtime/TempleSpeechDraft.cs), [TempleNpcDeparture.cs](../src/Runtime/TempleNpcDeparture.cs), [WorldTempleSpeech.cs](../src/Runtime/WorldTempleSpeech.cs), [TempleActivePreview.cs](../src/Preview/TempleActivePreview.cs) | Ensaio isolado da rota diplomática de 5 escolhas de Cameron (`scripts/actemvil.int`) em janela de texto, com integração explícita via HUD (`CommitTempleSpeech`) e persistência em `WorldCheckpoint` (schema v6+). |
| **Transição para Arroyo e Recompensas** | **Integrado à Sessão e Validado em Teste Headless** | [TempleVillageRoute.cs](../src/Runtime/TempleVillageRoute.cs), [ArroyoRewardProfile.cs](../src/Runtime/ArroyoRewardProfile.cs), [TempleVillageChecks.cs](../src/Preview/TempleVillageChecks.cs) | Rota até a porta 100, travessia com tecla `Enter` para o mapa 4, concessão de XP (600 XP na rota diplomática/desarmada ou 300 XP ao matar Cameron) e persistência de Karma e Reputação. |
| **Assets 3D de Natureza e Arquitetura do Templo** | **Exercitável no Protótipo Visual** | [NatureModels.cs](../src/Preview/NatureModels.cs), [NaturePicking.cs](../src/Preview/NaturePicking.cs), [TempleArchitecture.cs](../src/Geometry/TempleArchitecture.cs), [VisualPreferences.cs](../src/Runtime/VisualPreferences.cs) | Modelos GLB otimizados de rochas e árvores queimadas e kit Cega Inca glTF do Templo dos Ensaios (contornos originais, juntas, fosso, portas animadas e parede selada/explodida com moldura) substituem primitivas na cena, com picking 3D preciso e persistência de preferências visuais v2. |
| **Interação com a Anciã de Arroyo** | **Ensaio Desacoplado (1º Diálogo, Conversa Repetida `Node004` e Ramos de Missão/Lembrete `Node015`/`Node007`/`Node016`) com Integração à Sessão e Persistência (`v10+`)** | [ArroyoElderConsultation.cs](../src/Runtime/ArroyoElderConsultation.cs), [ArroyoElderStateProfile.cs](../src/Runtime/ArroyoElderStateProfile.cs), [ArroyoElderQuestProfile.cs](../src/Runtime/ArroyoElderQuestProfile.cs), [ArroyoElderWindow.cs](../src/Preview/ArroyoElderWindow.cs), [ArroyoElderConsultationPreview.cs](../src/Preview/ArroyoElderConsultationPreview.cs), [ArroyoElderConsultationChecks.cs](../src/Preview/ArroyoElderConsultationChecks.cs), [WorldSession.cs](../src/Runtime/WorldSession.cs), [WorldCheckpoint.cs](../src/Runtime/WorldCheckpoint.cs) | Ensaio interativo do primeiro diálogo (`Node001 → Node999`), da conversa repetida (`Node004 → Node013 / Node999`) e dos ramos de concessão/lembrete da missão (`Node015 → Node007 → Node016`, `gsay_message` 163), com bloqueio explícito de `Node005` (`metarule(17, 11) == 0`) e de `Node009` (`local_var(10)` fora de faixa para `DeclaredLocals = 10` em `scripts/scripts.lst`). Aplicação transacional explícita à `WorldSession` (`CommitElderDialogue`, `CommitElderRepeatDialogue`, `CommitElderQuestDialogue`, `CommitElderQuestRepeatDialogue`), gravando `GVAR_TALKED_TO_ELDER (531) = 1`, `GVAR_DEN_VIC_KNOWN (452) = 2`, `L7 = 1` e entrega única à bolsa de `152` Caps (`PID 41`, offset `126820`) + `1`x cantil de Vic (`PID 267`), com diálogo em `SavedElderState` (`v10+`) e custódia física em `SavedElderInventory` (`v14`); saves antigos com missão projetada ficam pendentes até retirada explícita com verificação de peso. |
| **Apresentação Visual / HUD** | **Protótipo visual com HUD modular ligada à sessão** | [TemplePreview.cs](../src/Preview/TemplePreview.cs), [ModularHud25D.cs](../src/Preview/ModularHud25D.cs), [HudLab.tscn](../scenes/HudLab.tscn) | Composição inferior com PNGs `USE_THIS`, escala configurável, log/cinto, dez lentes AP, HP/AC por sprites e hatch diagonal vermelha durante movimento/verde ao abrir. Botões usam os comandos da sessão; laboratório independente comprova apresentação e cliques em 1080p/1440p. MAP/PIP consultivos; perícias não implementadas ficam desativadas. [Escopo, calibração, F5 e evidências](hud-modular-25d.md). |
| **Demais Categorias de Assets 3D** | **Parcial (Importados, Não Mapeados na Cena)** | Pastas em `Assets/Containers`, `Assets/Furniture`, `Assets/Props` | Modelos GLB otimizados importados com `.import` válidos, aguardando mapeamento na cena para substituir objetos restantes. |
| **Combate por Turnos e Ações** | **Integrado à Sessão, Persistido e Exercitável no Protótipo** | [CombatSession.cs](../src/Runtime/Combat/CombatSession.cs), [WorldCombat.cs](../src/Runtime/WorldCombat.cs), [WorldTempleDuel.cs](../src/Runtime/WorldTempleDuel.cs), [WorldFirearms.cs](../src/Runtime/WorldFirearms.cs), [WorldThrow.cs](../src/Runtime/WorldThrow.cs), [CombatViewAdapter.cs](../src/Preview/CombatViewAdapter.cs) | Encontros por linha de visão CE, AP/ToHit/DT/DR do CE, `combat_ai` com pacotes de `ai.txt`, Healing Powder em combate (4 AP), desafio desarmado e morte de Cameron, duas mãos ativas + armadura e perks de armadura, requisito de Força e One Hander, tiros mirados (*called shots*), arremesso de lança e itens no chão, veneno de radscorpion, movimentação autônoma de criaturas, críticos do CE, armas de fogo (munição, recarga, rajada/dispersão, perks de arma) e rastreamento de cargas/pilhas de munição no mundo (checkpoint `v14`). |
| **Progressão, Ficha, Perks, Descanso e Medicina** | **Integrado à Sessão, Persistido e Exercitável no Protótipo** | [PlayerCharacter.cs](../src/Runtime/PlayerCharacter.cs), [CharacterFile.cs](../src/Import/CharacterFile.cs), [CharacterProgression.cs](../src/Runtime/CharacterProgression.cs), [WorldSkills.cs](../src/Runtime/WorldSkills.cs), [Perks.cs](../src/Runtime/Perks.cs), [WorldRest.cs](../src/Runtime/WorldRest.cs), [WorldMedicine.cs](../src/Runtime/WorldMedicine.cs) | Premades (`Narg`, `Mingan`, `Chitsa`) lidos dos `.gcd` originais; criação de personagem (40 pontos, até 2 traits e 3 tags); progressão de níveis por XP; gasto de pontos de perícia com custos do CE; Perks (`Lifegiver`, `Educated`, `Tag!`, `Mutate!`, `Here and Now`, `Swift Learner`); descanso (`pipboyRest`) e perícias médicas (`First Aid` e `Doctor` com kits e limite diário), todos persistidos no checkpoint `v14`. |
| **Build Android / Mobile** | **Não Verificado** | [Fallout Remake.csproj](../Fallout%20Remake.csproj#L4) | Existe declaração condicional de `net9.0` para Android, mas sem automação ou testes que comprovem a execução mobile. |

---

Atualização de apresentação em 12/11/2026: o combate possui mira no hover e contorno vermelho da silhueta animada de inimigos no hover/caminhada, composto acima da geometria opaca. Os HPs flutuantes de jogador e NPCs foram removidos; a HUD inferior preserva o HP da sessão. [Implementação, testes e limites de comprovação](combat-target-ui.md).

Atualização de interface em 13/11/2026: a biblioteca separa HRP 4.1.8 verificado e vanilla explicitamente autorizado para suas lacunas, preservando integralmente os PNGs `USE_THIS`. São 240 FRMs/287 PNGs e cinco atlas AAF com procedência individual, aliases/estados e uso ativo versus disponível no [catálogo consolidado](../ui/interface-library/assets.json). Menu/opções e molduras das conversas do Templo/Anciã usam recursos HRP; inventário, saque, ficha/criação, Pip-Boy, mapa, Skilldex, checkpoint e cursores reutilizam seleções vanilla com as ações existentes. A ficha recebeu fontes/cards originais, dados da sessão e abas PERKS/KARMA/KILLS. Skilldex/SPECIAL usam os mesmos counters USE_THIS da HUD; o menu usa cinco opções e moldura HRP. A HUD mantém o conjunto modernizado, cinto estendido por padrão e monitor menor com mensagens resumidas. Isso é integração de apresentação aos sistemas existentes, sem comprovar novas regras ou uma campanha completa. [Inventário de fontes](hrp-resource-inventory.md) e [integração, reprodução e upscale futuro](hrp-interface-integration.md).

## 4. Distinção Crucial: O que é o Protótipo Atual

O projeto atual **não é uma fatia vertical jogável de RPG comercial**. Trata-se de uma **cena de inspeção interativa e bancada de validação de regras** (`TemplePreview`):

1. **Sobre o Percurso Templo $\to$ Arroyo:**
   - **O que está comprovado:** No protótipo de teste headless ([TempleVillageChecks.cs](../src/Preview/TempleVillageChecks.cs)), a máquina de estados `WorldSession` é exercitada através de comandos simulados (botões de rota no HUD, tecla `U` para porta 100, tecla `Enter` na saída). O sistema transporta o personagem para o mapa 4 (`arvillag.map`), credita a recompensa de entrada uma única vez e salva o checkpoint com Karma e Reputação de Arroyo, verificando inclusive o retorno ao Templo sem duplicação de XP.
   - **O que NÃO existe:** Não há transição cinemática, não há salvamento de quests com interface de Pip-Boy, não há diálogos com outros habitantes da aldeia além da Anciã e a caminhada fora de combate ocorre por interpolação linear.
2. **Sobre Ensaios Desacoplados vs. Sessão:**
   - **Ensaio Desacoplado com Ponte de Integração (Cameron e Anciã):** Tanto o diálogo diplomático de Cameron ([TempleSpeechDraft](../src/Runtime/TempleSpeechDraft.cs) $\to$ `WorldSession.CommitTempleSpeech`) quanto o diálogo com a Anciã de Arroyo ([ArroyoElderConsultation](../src/Runtime/ArroyoElderConsultation.cs) / [ArroyoElderStateProfile](../src/Runtime/ArroyoElderStateProfile.cs) $\to$ `WorldSession.CommitElderDialogue` e `WorldSession.CommitElderRepeatDialogue`) iniciam como ensaios de consulta que não alteram a partida automaticamente durante a leitura. A promoção para a sessão viva ocorre exclusivamente mediante ação explícita de confirmação no HUD (`ApplyRequested` / `CommitElderDialogueRequested`), momento em que o estado validado (`GVAR_TALKED_TO_ELDER = 1` e locais do ator) é gravado na `WorldSession` e persistido em `WorldCheckpoint` (`SavedElderState`, schema `v10`–`v14`).

---

## 5. Suítes de Teste e Limites Reais de Comprovação

### A. Testes Sintéticos Unitários (`tools/TempleInspector`)
* **Comando:** `dotnet run --project "tools/TempleInspector/TempleInspector.csproj" -- --self-test`
* **Tempo:** Varia conforme o ambiente; os manifestos de validação registram a duração medida. Portável, sem Godot e sem arquivos externos.
* **O que comprova:** **619 grupos de teste** executados sobre fixtures sintéticas em memória (`Fixture`), cobrindo parsers binários, decodificação ACM/LIP, validação estrutural round-trip e detecção de corrupção via `MapLayoutWriter.Verify` ([StructuralTests.cs](../tools/TempleInspector/StructuralTests.cs#L22,L149)), regras do grid hex e pathfinder CE (incluindo desvio de armadilhas), combate por turnos desacoplado e IA tática, mundo vivo durante combate, armas de fogo, arremesso com classificação de parede e recuperação, drogas temporizadas (`Healing Powder` `-1 PE` por `360` min), criação/progressão de personagem, diálogos de Cameron e da Anciã (`Node001`, `Node004`, `Node015`, `Node007` e `Node016`, incluindo persistência da conversa repetida e dos ramos de missão/lembrete) e migração de checkpoints `v1` a `v14` + save slots (`CheckpointSlots`) + estado `Wander`.
* **O que NÃO comprova:** Não acessa os arquivos originais da instalação clássica (portanto, a suíte sintética isolada **não comprova** por si só a identidade byte a byte dos mapas reais em disco), não executa nós do Godot, não testa áudio, física ou compatibilidade de shaders.

### B. Relatórios de Conformidade de Dados
* **Comando:** `dotnet run --project tools/TempleInspector/TempleInspector.csproj -- --data-dir "<fallout2>" --<nome>-report`
* **Tempo Estimado:** ~0,5s por relatório.
* **O que comprova:** Conformidade estrita de offsets, tabelas e estruturas nos relatórios JSON contra os arquivos originais da instalação clássica. **É nesta etapa** que `MapLayoutWriter.Verify(map)` ([MapLayoutWriter.cs#L83-L87](../src/Import/MapLayoutWriter.cs#L83-L87)) lê os arquivos reais (`maps/arcaves.map` e `maps/arvillag.map`) da instalação, reconstrói os binários a partir dos campos interpretados e executa a comparação explícita byte a byte (`SequenceEqual`) contra os bytes brutos lidos da instalação, emitindo `"OriginalReconstruction": "verified"`.

### C. Validação Integrada Headless (`tools/Validate-Temple.ps1`)
* **Comando:** `powershell -File tools/Validate-Temple.ps1 -GodotExe "<godot-console.exe>" -DataDirectory "<fallout2>"`
* **O que comprova:** O validador reúne compilação C#, suíte sintética, relatórios JSON e execução in-engine headless de Nature, preview e cobertura em 26 etapas. Execução integral mais recente em `68cf042` (`19/11/2026`): **26/26 passos** aprovados com `619` grupos sintéticos, além de **16 suítes headless** (`--bloco-a-test`..`--bloco-f-test`, `--e2e-test` com 7 cenários, `--talking-head-test`, `--modular-hud-test`, `--interface-assets-test`, `--interface-layout-test`, `--fo4-actors-test`, `--custom-appearance-test`, `--inventory-drag-test`, `--friendly-interaction-test` e `--combat-target-test`). Logs são verificados contra exceções e mensagens de erro do Godot. *(Observação: 7 linhas apenas de indentação revertidas posteriormente em `TemplePreview.cs` foram seguidas de `dotnet build` limpo e reexecução de `619` grupos sintéticos.)*
* **O que NÃO comprova (Limitações Críticas):**
  - **NÃO comprova fidelidade visual ou ausência de falhas gráficas:** Por rodar em modo `--headless`, nenhum pipeline de rasterização ou apresentação na tela é testado.
  - **NÃO comprova ausência de vazamentos de memória:** Nenhum profiler de heap ou análise estrita de alocação de longo prazo é executado; apenas confirma que o processo encerra sem quebra de execução.

---

Relato da integração de `a099af8`, dependências locais e evidências: [integration-claude-2026-11-05.md](integration-claude-2026-11-05.md). A IA de armas dessa integração permanece coberta apenas por testes sintéticos, sem criaturas armadas nos mapas atuais.

## 6. Próximo Marco Oficial (Frente A)

`CONT-001` a `CONT-007` estão integrados. A confirmação de `Node015` entrega fisicamente **152 Caps PID 41** da Anciã (offset `126820` Vanilla / `232940` RPU) e cria **1 cantil de Vic PID 267**, com peso atômico e recibo persistido no checkpoint **v14**. Lembretes e save/load não duplicam a entrega. Saves v10–v13 com missão apenas projetada mantêm retirada explícita pendente. `Node009` continua recusado pelos limites de locais do script. Ver [contratos e limites](cont-007-elder-inventory.md) e [validação combinada](integration-cont-007-2026-11-06.md).

* **Incremento COV-001 — ataque no HUD:** QA Vanilla/RPU aprovada com rocha original medida, opt-in pelo HUD, clique real e captura em desktop isolado. Clássico recusa por `AimBlocked` sem gasto; meia cobertura permite tiro a 5%, consumindo 5 AP/1 bala. Checkpoint inalterado; arma fornecida e alvo reposicionado somente no ensaio. Ver [evidências e limites](cov-001-hud-attack.md) e [integração](integration-cover-hud-2026-11-07.md). A [auditoria da fonte alta Nature](cov-001-tall-source-audit.md) mede 88 árvores Vanilla/138 RPU no mapa 126 e demonstra divergências entre AABB e triângulos reais, sem ativar produtor alto. A [candidata de tronco de 2 cm](cov-001-trunk-proxy-draft.md) foi definida e recusada (`SamplesInconsistent`), sem ativação. A [auditoria por componente/segmentos](cov-001-trunk-segments.md) confirmou 922 faces no principal e quatro partes candidatas de 6–10 cm, mantendo a recusa na malha completa e zero fontes altas em produção. O [contrato composto isolado](cov-001-compound-contract.md) preserva uma chave por fonte e o OR dos volumes, sem consumo pelo runtime. O [vínculo isolado](cov-001-compound-binding.md) autentica raízes e bloqueadores atuais, filtra fontes inativas e recusa capturas divergentes, sem registrar política no jogo. Próximo recorte: projetar um adaptador experimental de combate em fixtures sintéticas, mantendo opt-in e bloqueadores CE. Não há CONT-008 definido.

### Frente B — COV-001: núcleo opcional e ensaio medido

O incremento integrado liga rochas baixas medidas à WorldSession por opt-in no HUD, desligado por padrão, com preferência separada e reaplicação após save/load/reset. Os testes e contratos dessa frente foram preservados na integração CONT-007; a QA conjunta mantém a cobertura ligada durante entrega da Anciã, save/load v14 e retirada legada. A política RPU exclui os três Talking Heads da leitura do remake, mantendo-os instalados; a validação usa o RPU atual diretamente. Ataque em WorldSession comprovado por fixture sintética; produtor de fontes altas/quinas e percepção 3D ainda pendentes. Ver [registro COV/Claude](integration-world-claude-2026-11-06.md), [limites](cov-001-world-cover.md), [política RPU](rpu-mods-2026-11-06.md) e [integração CONT-007](integration-cont-007-2026-11-06.md).

### Apresentação do Claude — criaturas e props

A consolidação até `c36c9fe` acrescenta armas do inventário MAP, animações de formigas/radscorpions e humanos, lança na mão, ajuste de câmera/escala e armadilhas Vanilla para jogador, luta e andarilhos. Preserva os props e bloqueadores anteriores, recibo v14 e cobertura. Armadilhas RPU jogáveis desde a auditoria própria dos 18 programas reescritos (`TrapRules.Rpu`: d100 de crítico no `roll_vs_stat` e Light Step), em `temple-traps-2026-11-07.md`. Ver [registro e limites](integration-worktrees-2026-11-07.md). Assets permanecem locais, fora do Git.

### Narg, Cameron e lança inicial — worktree Codex

Os modelos FO4 aprovados pelo Claude estão na cena de jogo, com clips de lança por mão e eventos de sacar/guardar. Todos os perfis iniciam com uma lança PID 7 na mochila, sem equipar. Kit persistido pelas rotas existentes, sem duplicação ao restaurar; checkpoint v14 preservado. Suíte atual: 586 grupos. Fontes, hashes, evidências e limites em [fo4-world-integration.md](fo4-world-integration.md). O [seletor de aparências](character-appearance-selector.md) vincula Narg, Mingan e Chitsa aos seus modelos próprios e permite escolher os 30 presets entregues pelo Gemini (15 masculinos e 15 femininos), com identidade cosmética opcional persistida no personagem.

### Interação por mouse, corrida e limpeza visual — worktree Codex

Observação padrão, mão após 0,5 s, clique com aproximação e interação, M/direito para controlar o cursor, Alt com cores por conteúdo e corrida por duplo clique fora de combate. Marcadores ENTRADA/cones de diagnóstico/seleção amarela ocultos e saídas discretas. Travessia aguarda abertura da porta e ataques aguardam o clipe completo. Identidades originais e checkpoint v14 preservados. [Comportamento, verificações e limites](friendly-world-interaction.md).

### Inventário clássico e transferência por arrastar e soltar

Os modelos locais de potes e ossadas do Claude também estão copiados/importados na worktree Codex, com mapeamento existente preservado e hashes por arquivo. [Integração e validação](containers-claude-integration.md).

PlayerBagWindow e ContainerLootWindow usam sprites, slots e gestos nativos de drag/drop; a HUD mantém a chapa modernizada e exibe o item ativo. Depósito em recipiente comum acessível tem ledger de origem separado, extensão opcional Stored no v14 e validação de peso/identidade/alocações. 581 grupos sintéticos; cenário de mouse real, quantidade, cancelamento e save/load. [Contratos, assets e evidências](inventory-drag-and-transfer.md).

---

## 7. Backlog Concluído (`16/11`–`20/11`) e Roteiro da Próxima Frente

- **Concluído e integrado em `68cf042`:** Os **33 itens (Blocos A–F)** + revisão de SFX do Fallout 4, opção *Wasteland Spears*, uso de consumíveis no inventário clássico e penalidade temporária do `Healing Powder` (`PE -1` por `360` min), além do **Talking Head do Cameron** (ACM corrigido + `.lip`, `258dd7c`), realce de seleção na ficha `CHAR`/criação (`8555c9c`, `93d4ca7`) e desvio de armadilhas descobertas (`65af4e6`). Ver [Backlog de Melhorias e Evolução do Gameplay](BACKLOG_MELHORIAS_2026-11-16.md).
- **Concluído e integrado em `f856cf7` (Prólogo de Arroyo `PRL-01`/`PRL-02` + `PRL-04` + Overhaul de Arroyo):**
  - **PRL-01/PRL-02 (`bb4dde7`):** Travessia do prólogo (`maps/arvillag.map`, `maps/argarden.map`, `maps/arbridge.map`, `maps/artemple.map`), saída `ExitStatus.WorldMap`, interpretador de diálogo `.int` (`IntDialogueMachine`, `WorldScriptDialogue`), missões de Arroyo (`Smoke`, `Spore Plants` imóveis de alcance 2, poço via `Repair`, treino do Jordan, lança de Mynoc/Morlis), `Skilldex` ativo para `Repair`/`Science`/`Steal` (com plantio e hostilidade da aldeia após flagrante), ervas e geckos em `argarden`. Validado por `--prologue-test` e 5 novos relatórios CLI.
  - **PRL-04 + Overhaul de Arroyo (`20549ed`):** Terreno 3D PBR sombreado (`arvillag`/`arbridge`/`argarden`), criaturas 3D FO4/FNV (`Brahmin`, `SporePlant`, `Dog`), 15 NPCs humanos 3D de Arroyo, Talking Heads vanilla (Anciã e Hakunin com ACM/LIP), janelas clássicas `NpcDialogueWindow`, `BarterWindow` e `WorldMapWindow` (aberta ao cruzar saída `WorldMap`), áudio ambiente ACM (`17arroyo`/`13carvrn`/`03wrldmp` + vento/latido/passos), limites de câmera/caminhada pelos `Scroll Blocker` originais (`MapScrollBounds`), zoom `[8..24]`, trava `Q/E` com toggle em `PREFERENCES`, `OriginalMapRenderer` (`Render-OriginalMap.ps1`), caverna/cachoeira de saída do Templo, tendas abertas alinhadas sem clipping com remoção apenas de `TentRoof`, Santuário 3D da Cabeça do Chosen One, carrinho de madeira + pá e sons FO4 de soco desarmado (`unarmed_swing`/`unarmed_hit`). Validado por `--prl04-test`, `--bloco-f-test` e captura D3D12 em desktop isolado.
  - **Validação integrada (`f856cf7`):** **651 grupos sintéticos**, **28/28 etapas no `Validate-Temple.ps1`** (incluindo `--prologue-test` e `--prl04-test`), `--bloco-f-test`, `--fo4-actors-test`, `--interface-assets-test`, `--friendly-interaction-test` e sincronização completa de `Assets/` (2.297 arquivos, 0 ausentes) nas 8 worktrees.
- **O PRL-03 integrou o escambo em Arroyo.** O botão BARTER usa o estoque original da aldeia e da ponte. [WorldBarter](../src/Runtime/WorldBarter.cs) confirma ambas as ofertas com peso líquido, preserva a origem dos itens e persiste a troca no checkpoint v14. [BarterRules](../src/Runtime/BarterRules.cs) calcula o preço com perícia, perks e reação e soma Caps a valor nominal. A Anciã mantém as 152 Caps da missão. Em RPU, a janela de diálogo existente abre a troca com dados MAP/PRO verificados. A validação headless `--prl03-test` cobre Vanilla, RPU, troca com Lucas e recarregamento depois de consumir o item comprado.
- **O PRL-05 integrou a viagem entre Arroyo e Klamath.** [WorldMapTravel](../src/Runtime/WorldMapTravel.cs) controla saídas, posição, névoa, relógio e cura durante a marcha. O checkpoint v14 retoma a rota em andamento. A entrada original leva a Downtown Klamath no mapa 9, elevação 0, hex 25075, com apresentação genérica. O teste headless `--prl05-test` percorre o Templo, a vila, os jardins e a ponte, recarrega a marcha para Klamath e confirma a volta a Arroyo. O tempo de viagem usa uma aproximação por terreno.
- **Próxima frente planejada:** `SAV-002` (*Movement Undo*), `COV-001` alto, `REA-001` (*Overwatch*) e base de `CMP-001`. Ver [Roteiro da Próxima Frente — Prólogo Arroyo, Barter & Mapa-Múndi](roadmap/prologo-arroyo-roadmap.md).

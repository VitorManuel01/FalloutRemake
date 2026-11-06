# Integração da recompensa física da Anciã

Montagem em `D:\Dev\FalloutRemakeIntegracao` (`integration/work`) sobre `406e196`, recebendo os 35 arquivos revisados de `D:\Dev\FalloutRemakeCodex` (`agent/codex-work`, base `b6d9ee3`). O implementador não criou commit. O integrador promove a main somente após validação e revisão independente; sem push.

## Comportamento e compatibilidade

- `WorldElderInventory` e `ItemGrants` materializam 152 Caps PID 41 da Anciã e 1 cantil PID 267, com peso atômico e recibo. Repetição, lembrete e reload não concedem novamente. Novos saves usam v14; v1–v13 continuam validados por seus contratos; v10–v13 com recompensa projetada têm retirada explícita pendente.
- A aplicação 3-way preservou COV, filtro RPU, criaturas/props e todos os testes recentes. Os conflitos foram resolvidos em `WorldSession.Reset` (limpa perfil COV e recibo), documentação e marcadores do validador. Permanecem `ResetCombatCover`, `CheckMeasuredNatureCover`, apphost e as 24 etapas atuais.
- A QA da consulta agora liga COV temporariamente, verifica a recompensa, salva/carrega v14, exercita retirada legada e confirma preferência/perfil intactos. A escolha anterior é restaurada e nenhum arquivo de preferência do usuário é escrito. Marcador adicional: `ARROYO_ELDER_INVENTORY_COVER_OK`.
- Nenhum asset, arquivo da instalação Fallout, ID original, programa INT ou texto MSG foi alterado. O cantil criado usa chave de concessão e metadados explícitos, sem fingir um registro binário original.

## Evidências próprias

- Antes da montagem: **515 grupos aprovados**; depois: **526 grupos**, incluindo os 11 de CONT-007 e os testes COV/RPU anteriores. Logs `.local/cont007-integration-{baseline,after}.log`.
- Build Godot C#: **zero erros e avisos**, `.local/cont007-integration-build.log`.
- Vanilla: **24/24 etapas aprovadas**, `.local/temple-validation-20261106-163321-9b81ff7c/manifest.json`, incluindo entrega + COV.
- RPU instalado: **24/24 etapas aprovadas**, `.local/temple-validation-20261106-194408-d7f3343f/manifest.json`. A primeira tentativa foi interrompida antes dos relatórios e não produziu manifesto; não é evidência de aprovação.
- Ambas as suítes confirmam **526 grupos**, builds sem erros/avisos, stderr Godot vazio, os marcadores anteriores de COV/criaturas/props e os novos marcadores de recompensa. `ARROYO_ELDER_INVENTORY_COVER_OK` registra 30 fontes Vanilla/31 RPU, entrega única e preferência preservada com save/load v14 e retirada legada v13.
- Origem revisada por `inspect_elder_custody`; interseções avaliadas por `inspect_cover_integration`. O commit depende da revisão final do conjunto staged e das evidências próprias, registradas em `.local/cont007-integration-manifest.json`.

## Preservação e limites

A principal tinha arquivos untracked preexistentes no addon Tripo e em metadados de imagens; o levantamento está em `.local/cont007-main-preexisting-state.json`. Eles não entram neste commit e não são removidos. O novo trabalho de armas do Claude posterior a `e6fab5b` também permanece fora desta integração.

A entrega promove a consulta auditada à sessão; não constitui execução geral de scripts de missão nem diálogo final completo. O baú foi exercitado diretamente no domínio, sem simular toda uma campanha com entrega seguida de duelo/custódia. Headless não prova apresentação gráfica. O próximo recorte proposto é a previsão visual de um ataque COV-001 pelo runner isolado, sem inventar CONT-008.

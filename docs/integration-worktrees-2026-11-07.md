# Consolidação do trabalho e sincronização das worktrees

Base principal `73dee6b`; montagem primeiro em `D:\Dev\FalloutRemakeIntegracao` (`integration/work`), promoção local da principal somente após validação e revisão. Sem push. Os manifests e backups ficam em `.local/`, fora do Git.

## Conteúdo preservado

- Claude até `c36c9fe`: armas de criaturas pelo inventário MAP, animações de formigas/radscorpions e humanos, lança equipada, câmera/escala/movimento e armadilhas por hex de jogador, combate e andarilhos. A captura/restauração mantém simultaneamente `ElderInventory` v14 e `Traps`; Reset preserva a escolha de COV e limpa sua geometria, recibo e armadilhas.
- Pendências antigas foram commitadas antes de sincronizar: `77e231d` (COV inicial), `1fe7a60` (COV WorldSession), `02062af` (QA HUD), `af9b69c` (CONT-007 e configuração local), `1308431` (Argon/addon), `02f8dbd` (metadados Claude) e `8021f2e` (arquivos locais da principal). As entregas de gameplay antigas já estavam integradas; sua reconciliação conserva a árvore atual e seus commits no histórico, sem repor versões obsoletas de código/documentação.
- Os metadados de imagens usam os UIDs da principal. UIDs alternativos e a ativação local do Tripo/`last_cleanup` do Codex ficam preservados nos snapshots. O addon é versionado, mas permanece **desativado** na configuração compartilhada; a revisão encontrou caminhos de importação a confinar antes de habilitá-lo.
- Ferramentas de rigging e documentação locais foram versionadas. O validador recusa execução vazia e oferece `--no-report`; o enxerto compara o grafo reaberto, incluindo hierarquia. Dez verificações Python e a leitura de Cameron/Narg (26 clips) passaram sem modificar os modelos/relatórios protegidos.

## Limite explícito do RPU (superado)

> Atualização posterior: os 18 programas RPU foram auditados como um segundo modelo (`TrapRules.Rpu`); `TempleTrapDataCompatibility` foi removida e o RPU passa a emitir `TRAPS_OK`. Ver `temple-traps-2026-11-07.md`.

A auditoria real encontrou diferenças nos **18 programas** e na posição/raio de uma fonte. `TempleTrapDataCompatibility` exige SHA-256 do mapa, scripts.lst e dos 18 INT para reconhecer **capacidade indisponível**, nunca equivalência à regra Vanilla. Vinte mutações em memória foram recusadas. `TempleTrapProfile.Create/Audit` não foi alterado.

No Vanilla, `TRAPS_OK` comprova as 18 armadilhas, descoberta/desarme e persistência. No RPU conhecido, `TRAPS_RPU_UNSUPPORTED_OK` comprova ação indisponível no HUD, nenhuma armadilha/evento aplicado e checkpoint inalterado. Dados desconhecidos continuam produzindo warning/recusa. A marca comum `TRAPS_QA_OK` distingue esses resultados; a aprovação do pipeline RPU não significa armadilhas RPU jogáveis.

## Assets e validação

Os **42 arquivos locais** da entrega visual (cinco GLBs, 16 texturas e 21 sidecars) e **42 caches existentes** são transportados por SHA-256, com backup de destinos diferentes e união dos UIDs necessários, preservando os registros anteriores. Nenhum GLB, textura ou `.import` é gerado, e nenhum deles entra no Git. A sincronização de Git não altera configurações de dados, saves ou preferências ignorados.

- Baseline: 526 grupos; combinação Claude: 538; teste de persistência conjunta: 539; compatibilidade RPU: **542 grupos aprovados**. Build Godot sem avisos/erros.
- `Validate-Temple.ps1` passa a exigir a QA de armadilhas e inclui `--cover-hud-test`: **25 etapas por perfil**. Manifestos finais, revisões, hashes, transporte visual e estado das oito worktrees: `.local/sync-final-manifest.json`.
- Suítes completas aprovadas **25/25 nos dois perfis**: Vanilla `.local/temple-validation-20261107-120202-34a44be6/manifest.json`; RPU `.local/temple-validation-20261107-120755-6cf36c70/manifest.json`. O RPU emite `TRAPS_RPU_UNSUPPORTED_OK`, sem `TRAPS_OK`; Vanilla confirma as 18 fontes. Capturas `sync-scene-review` e `sync-rpu-scene-review` aprovadas em desktop isolado, `Default` antes/depois, stderr vazio.
- O ensaio de ataque com cobertura continua controlado, com arma fornecida e alvo reposicionado; não comprova aquisição/custódia normal dessa arma.

Próximos recortes: auditar separadamente as regras de armadilhas RPU e continuar COV-001 por uma fonte alta real. Não há novo CONT-008 definido.

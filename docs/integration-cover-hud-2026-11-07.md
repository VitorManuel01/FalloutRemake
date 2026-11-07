# Integração da QA de ataque com cobertura

Base `f0c22fa`, origem `D:\Dev\FalloutRemakeCoverHud` (`codex/cover-hud-attack`), montagem em `D:\Dev\FalloutRemakeIntegracao` (`integration/work`). Os nove arquivos da entrega foram conferidos por SHA-256 e transferidos sem conflitos. O código permanece idêntico ao revisado; somente a documentação recebe o estado da integração e este registro. Promoção local por fast-forward após validação e revisão independente, sem push.

- Origem: 526 grupos antes/depois, build sem avisos/erros e regressão completa RPU **24/24**, manifesto `D:\Dev\FalloutRemakeCoverHud\.local\temple-validation-20261107-110721-7f7c87e9\manifest.json`.
- As seis capturas Vanilla/RPU da origem foram conferidas por hash; o runner isolado manteve `Default` antes/depois. [Detalhes e reprodução](cov-001-hud-attack.md).
- Validação própria e hashes finais: `.local/cov-hud-integration-manifest.json`. Testes sintéticos, QA HUD nos dois perfis e ciclo anterior `--cover-runtime-test`; build e logs verificados sem avisos/erros.
- Os 29 arquivos untracked preexistentes na principal, incluindo addon Tripo e arquivos de rigging, foram registrados em `.local/cov-hud-main-preexisting.json` para preservação. Não pertencem ao commit. Nenhum asset, `.import`, dado original ou trabalho pendente do Claude entra nesta integração.

O incremento comprova um **ensaio controlado**, com pistola PRO 8/munição PRO 29 fornecidas e combatente original reposicionado somente na luta. Modo clássico: `AimBlocked`, 12% teóricos sem gasto; opt-in: meia cobertura, raw −18, chance/resolução 5%, AP 7→2 e munição 12→11. A luta é abandonada, sem `CommitCombat`; o checkpoint permanece idêntico. Não comprova aquisição/custódia da arma nem encontro natural na vila.

Próximo recorte proposto de COV-001: auditar uma fonte alta real e sua ligação à geometria original, antes do produtor de cobertura total/quina. Percepção 3D continua pendente; não há CONT-008 definido.

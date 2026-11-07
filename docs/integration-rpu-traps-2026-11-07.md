# Integração das armadilhas RPU

Origem: Claude `778109d`, sobre a consolidação `29ae3fa`. Montagem em `D:\Dev\FalloutRemakeIntegracao`, sem conflitos e sem alteração de assets/dados originais. A promoção da principal e a sincronização das oito worktrees seguem a validação e revisão independente; sem push.

O novo `TrapRules.Rpu` reconhece seis procedimentos normalizados, incluindo `roll_vs_stat`. A execução sorteia d100 antes do d10 de percepção, usa Luck para a mensagem crítica e faz o sorteio de Light Step no tile, mesmo para quem não tem o perk. Evitar a lança ainda consome a armadilha. Tile, raio, SID, variável e origem continuam vindo dos dados originais.

O classificador de RPU indisponível e seus três grupos de testes foram retirados. Um grupo de regras RPU foi acrescentado: **540 grupos**, contra 542 anteriores; essa diferença é esperada. O teste de persistência conjunta de recibo v14, armadilhas e COV permanece. Programas sem correspondência continuam recusados e desligados com aviso no HUD.

## Evidência

- Claude: **25/25 por perfil**, Vanilla `.local/temple-validation-20261107-195913-ce30eaac/manifest.json`, RPU `.local/temple-validation-20261107-200421-f3640a7f/manifest.json`.
- Revisão independente recalculou os seis fingerprints; os 18 programas RPU foram reconhecidos. Seis mutações em memória, uma por procedimento, foram recusadas, inclusive no helper; originais preservados. Prova: `D:\Dev\FalloutRemakeClaude\.local\rpu-trap-mutation-proof.json`.
- Validações próprias, hashes finais e promoção: `.local/rpu-traps-integration-manifest.json` no integrador. A QA deve emitir `TRAPS_OK` com regras `Rpu`, descoberta/desarme por 25 XP e estado salvo, sem o marcador anterior `TRAPS_RPU_UNSUPPORTED_OK`.
- Validação própria aprovada: **540 grupos**, build sem avisos/erros, relatórios com 18 fontes de cada perfil e RPU completo **25/25** (`.local/temple-validation-20261107-223710-06ffc32d/manifest.json`). A execução confirmou `TRAPS_OK (Rpu)` e preservou os ensaios de recompensa v14 e cobertura.

Limite menor: a mensagem crítica de descoberta não é transportada pelo evento `TrapTriggered` do combate, que mostra a mensagem genérica; descoberta, dano e persistência não são afetados. As limitações visuais e a ausência do item lança criado no chão continuam descritas em [armadilhas](temple-traps-2026-11-07.md).

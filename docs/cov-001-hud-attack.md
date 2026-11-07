# Ensaio de ataque com cobertura no HUD

Entrega de 07/11/2026 em `codex/cover-hud-attack`, base `f0c22fa`, worktree `D:\Dev\FalloutRemakeCoverHud`. Montagem revisada em `integration/work`; ver [registro de integração](integration-cover-hud-2026-11-07.md). Os caminhos de evidência abaixo pertencem à worktree de origem.

`--cover-hud-test` abre Arroyo original e mede Nature como no jogo. A QA fornece uma pistola **PRO 8** com munição **PRO 29**, posiciona o jogador e reposiciona somente um combatente original dentro da luta, junto de `RockS01` no hex **8699**. Não altera o MAP, a rocha ou suas identidades. Usa `WorldSession.BeginCombat`, o sinal do botão de cobertura e os handlers reais `CombatHoverAtScreen`/`CombatClickAtScreen`.

| Opção | Previsão e clique | AP | Munição |
| --- | --- | --- | --- |
| Desligada | `AimBlocked`: a rocha bloqueia pela regra clássica; os 12% exibidos são cálculo teórico, sem tiro permitido | 7 → 7 | 12 → 12 |
| Ligada | `Ready`, meia cobertura; −20 acerto/+10 AC; raw 12 → −18, chance limitada a 5%; resolução coincide com a previsão | 7 → 2 | 12 → 11 |

O RNG produz erro ordinário para evitar morte; a previsão não consome RNG, AP ou munição. A opção permanece indisponível durante a luta. Ao terminar, a QA abandona a luta e restaura posição, preferência e arma; os bytes do checkpoint continuam idênticos. Não chama `CommitCombat` nem grava saves/preferências do usuário.

## Validação

- Suíte sintética antes/depois: **526 grupos aprovados**. Build Godot: **0 avisos/erros**.
- QA headless: Vanilla e RPU instalado aprovados, stderr vazio. Marcadores `COV_HUD_CLASSIC_OK`, `COV_HUD_HALF_OK`, `COV_HUD_ATTACK_OK`.
- Regressão completa no RPU instalado: **24/24 aprovada**, `.local/temple-validation-20261107-110721-7f7c87e9/manifest.json`, incluindo 526 grupos e os fluxos anteriores de combate, Anciã/recibo v14 e cobertura. A nova QA de ataque roda separadamente, sem inflar essa contagem.
- Capturas finais Vanilla/RPU: `.local/cov-hud-{vanilla,rpu}-final-result.json`, ambas `Passed=true`, desktop de entrada `Default` antes/depois, stderr vazio. Os três PNG de cada perfil (`cover-off`, `cover-on`, `cover-fired`) foram inspecionados; mostram a rocha identificada, meia cobertura e o saldo após o tiro. O runner exige os três arquivos não vazios.
- Relatórios: `.local/cov001-hud-0EDCDFF2AFB6.json` (Vanilla) e `.local/cov001-hud-DD8C7B1BAC13.json` (RPU), com fonte da rocha, hash do modelo, alvo original, posições de QA e previsão/resolução.

## Reproduzir

Com `$GodotExe` apontando para o executável console existente e `$DataDirectory` para a instalação a testar:

```powershell
& $GodotExe --headless --path . -- --cover-hud-test --data-dir $DataDirectory
powershell -File tools/Run-QuietGodot.ps1 -GodotExe $GodotExe -ProjectPath $PWD -CapturePath "$PWD/.local/cover-hud.png" -DataDirectory $DataDirectory -Check CoverHud -TimeoutSeconds 90
```

O parâmetro opcional `DataDirectory` do runner dispensa alterar a configuração local para alternar perfis. Sem ele, continua usando a configuração existente.

## Limites e continuidade

É um **ensaio controlado de integração**, sem obtenção da pistola na campanha, custódia/persistência da arma, encontro natural na vila ou percepção 3D comprovados. O alvo usa marcador provisório; não há animação de disparo. Corpo de referência e AABBs mantêm os limites de [WorldSession/HUD](cov-001-world-cover.md). Nenhum asset ou `.import` foi gerado ou alterado por este incremento.

Após integrar esta entrega, o próximo recorte proposto de COV-001 é auditar uma fonte alta real e seu vínculo à geometria original antes de implementar o produtor de cobertura total/quina. Não há novo CONT-008 definido.

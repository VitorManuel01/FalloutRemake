# Mira e contorno de inimigos no combate

Implementação em `D:\Dev\FalloutRemakeCodex`, 12/11/2026.

## Comportamento integrado

- `CombatHoverAtScreen` ativa a mira no ponteiro e o contorno vermelho do inimigo vivo selecionado pelo mesmo `EnemyAtScreen` usado no ataque.
- Passar o ponteiro sobre a HUD, sair do alvo, abrir uma janela modal ou perder o turno do jogador remove a mira. Um inimigo andando pode continuar contornado independentemente do hover.
- `RefreshCombatTargets` acompanha o movimento real do modelo (`ActorRig.Moving`) e o deslocamento de sua posição visual; isso inclui o catch-up da animação após um tween.
- Ao encerrar/descartar combate ou reconstruir a cena, as camadas originais das malhas e o cursor são restaurados.
- Os nós `CombatHitPoints` foram removidos para jogador e NPCs. HP permanece na HUD inferior e nos painéis de consulta existentes.

## Renderização

`CombatTargetPresentation` usa um `SubViewport` transparente com o mesmo `World3D`, as mesmas malhas e os mesmos skeletons animados da cena. Não instancia cópias dos atores nem altera seus materiais ou assets.

Durante o destaque, somente as malhas efetivamente visíveis do inimigo recebem temporariamente a camada 20 (`1 << 19`). A câmera auxiliar renderiza essa camada sem as paredes. Um shader 2D desenha a diferença entre o alpha dilatado e o alpha original: borda vermelha de aproximadamente 1,6 pixels, sem preencher o corpo. A composição fica acima do mundo e abaixo da HUD.

A câmera da máscara acompanha projeção, transformação, zoom, offsets e tamanho da câmera principal. Seu `Environment` próprio mantém o efeito separado de SSAO/glow/fog da cena. A renderização auxiliar fica desativada quando não há alvo destacado.

Fundamentos das APIs: [Viewport](https://docs.godotengine.org/en/stable/classes/class_viewport.html) e [Camera3D](https://docs.godotengine.org/en/stable/classes/class_camera3d.html).

Arquivos:

- `src/Preview/CombatTargetPresentation.cs`: máscara, contorno e retículo 2D.
- `src/Preview/CombatTargetPreview.cs`: ligação com hover e caminhada reais.
- `src/Preview/CombatViewAdapter.cs`: seleção/combate existentes e remoção dos HPs flutuantes.
- `src/Preview/CombatTargetChecks.cs`: verificações e capturas controladas.

## Evidências e limites

- Build C# sem avisos/erros; 567 grupos sintéticos aprovados antes/depois.
- `--combat-target-test` headless: hover/saída/HUD, inimigo andando por proposta de movimento real, zoom/rotação, malhas compartilhadas, ausência de HPs flutuantes e limpeza ao descartar a luta.
- Captura isolada `-Check CombatTargets`: hover, caminhada, obstáculo opaco e alvo limpo. Desktop de entrada `Default` antes/depois.
- Na prova gráfica com oclusor temporário: 7.790 pixels de alpha da criatura skinned, 7.721 cobertos pelo obstáculo e 1.926 pixels vermelhos entre 4.220 amostras de borda externa. A região da mira foi excluída da contagem; a verificação não pode passar contando apenas o retículo.
- Parede original do Templo comprovada separadamente: offset `252884`, tile `25900`, cutaway desligado. Os 5.309/5.309 pixels internos permaneceram iguais ao ocultar temporariamente somente o modelo, comprovando que a parede cobre o corpo; 2.400/4.068 amostras externas continuaram vermelhas fora da região da mira. Evidência em `.local/combat-target-original-wall.json` e captura `.local/combat-outline-wall.target-original-wall.png`.
- Regressões direcionadas `--modular-hud-test` e `--scene-review-test` aprovadas, incluindo comandos de combate/inventário, limites da HUD e inspeção da cena.
- A luta e o obstáculo temporário pertencem somente à fixture de QA. A fixture abandona o combate, restaura sua posição e verifica o checkpoint serializado idêntico; não grava a partida do jogador.
- Essa captura controlada comprova o funcionamento gráfico do contorno através de geometria opaca; não é uma alegação de equivalência quadro a quadro ao renderer original nem uma partida manual completa.
- Nenhuma regra de combate, PRO/MAP/INT/MSG, GLB ou `.import` em `Assets/` foi alterada.

Logs e imagens: `.local/combat-outline-*`, `.local/combat-outline.target-*.png` e `.local/combat-outline-wall.target-*.png`.

Comandos: `Godot --headless --path <worktree> -- --combat-target-test`; para imagens, `tools/Run-QuietGodot.ps1 ... -Check CombatTargets`.

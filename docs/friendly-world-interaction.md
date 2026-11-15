# Interação por mouse e limpeza do cenário

Implementação na worktree `D:\Dev\FalloutRemakeCodex`, em 15/11/2026. A HUD modernizada e os assets `USE_THIS` permanecem como apresentação principal.

## Uso

- Observação é o modo inicial, inclusive ao entrar em combate. Hover identifica objetos pelo texto original no log; paredes, piso, saídas e marcadores técnicos não geram mensagens de observação. A mesma identidade tem intervalo mínimo de quatro segundos entre mensagens.
- `M` alterna observação/movimento. Botão direito só sai do movimento. No mundo, movimento esconde o ponteiro e utiliza o hexágono vermelho; sobre a HUD ou uma janela o ponteiro continua disponível.
- Após 0,5 s sobre porta, recipiente ou cadáver com itens, aparece o ícone original de mão e a ação correspondente. Clique antes desse intervalo apenas observa. O clique de interação aproxima o personagem por uma rota real e executa a ação ao chegar. Se já estiver caminhando, termina o passo atual antes de recalcular a aproximação. Esc, outra ordem, troca de mapa/sessão/modo ou abertura de janela invalidam a ação pendente.
- Porta destrancada alterna abrir/fechar. Porta trancada usa a tentativa de arrombamento existente, quando permitida pelo runtime, e abre se destrancada. Scripts indisponíveis, fechaduras emperradas, distância, bloqueios e recusas conservam as regras existentes.
- Recipientes e cadáveres abrem a janela de transferência existente; o clique não coleta itens remotamente. Cadáver vazio não oferece a mão. `Defeated` determina a morte: `ItemTransferSession.IsBody` sozinho também pode identificar inventário de um NPC vivo.
- `Alt` segurado realça interagíveis em amarelo fosco, recipientes com itens em dourado e cadáveres com itens em vermelho. Soltar Alt remove esses realces. O contorno vermelho de inimigos ao mirar/andar em combate continua independente.
- Duplo clique no mesmo hexágono solicita corrida fora de combate: `RunForward`, deslocamento 1,7×, mantendo a passagem por cada hex e seus scripts/armadilhas. Clique simples caminha; combate conserva movimento por AP.
- Novos ataques, mira e fim de turno aguardam o clipe de ataque e a fila de animações. `Ctrl+clique` preserva a janela de ataque mirado; o botão direito fica dedicado a sair do modo movimento. Arrastar a câmera usa o botão do meio; WASD, roda e Q/E continuam disponíveis.

## Apresentação e contratos

`WorldVisualCleanup` oculta o círculo/texto ENTRADA, cilindros marrons de diagnóstico e proxies de portas que já possuem modelo. Não remove corpos, colliders, modelos importados ou suas identidades. Saídas usam desenho achatado, sem emissão, com alpha 0,12. Seleção conserva os dados do inspetor, mas não desenha anel/seta amarelos.

`DoorAnimationGates` mantém a navegação lógica existente e impede que o avanço apresentado atravesse uma porta enquanto seu clipe de abertura está em execução. Rotas de movimento de combate também verificam essa espera antes de consumir AP. Estados carregados são apresentados na pose final, sem espera artificial.

`FriendlyInteractionPreview` e `FriendlyGroundInteraction` reutilizam portas, inventário, transferência, pickup e conversas já disponíveis. Nenhum sistema de loot ou diálogo paralelo foi criado. Os realces reutilizam `CombatTargetPresentation` com máscaras separadas, cores distintas e os modelos realmente visíveis. Os eventos de lança e a seleção de modelos FO4 permanecem nos mesmos atores.

As alterações são da camada `src/Preview`. Não alteram IDs, MAP/PRO/MSG/GAM, binários GLB ou o contrato do checkpoint v14.

## Verificação

- Compilação: `.local/friendly-build.log`.
- Suíte sintética antes: `.local/custom-models-after.log`, 586 grupos.
- Suíte sintética depois: `.local/friendly-after.log`, 586 grupos.
- Cenário integrado headless: `.local/friendly-headless.log`, `--friendly-interaction-test`.
- Cenário gráfico isolado: `.local/friendly-visual.json` e capturas `friendly-visual.friendly-*.png`, usando `tools/Run-QuietGodot.ps1 -Check FriendlyWorld`.
- Regressão gráfica do combate: `.local/friendly-combat-targets.json`, aprovada. Contorno sobre inimigo em movimento, retículo, ausência de HP sobre a cabeça e contorno através de uma parede original foram conferidos por pixels: 2.407 pixels vermelhos de borda, com 5.324 pixels do corpo encobertos pela parede no enquadramento controlado.
- `CheckWorldVisualCleanup` compara checkpoint, IDs, corpos, colliders e navegação antes/depois da limpeza.
- `CheckFriendlyWorld` exercita eventos M/direito e Alt, ausência de seleção amarela, cores de porta/recipiente e limpeza ao soltar Alt.
- `CheckFriendlyInteractions` exercita hover 0,49/0,51 s, ícones originais, aproximação, troca de ordem durante um passo, janela de transferência, esvaziamento e cancelamento. O caso de cadáver usa uma **fixture de checkpoint explicitamente controlada**, validada pelo domínio com fonte/XP/estado de porta originais; não representa uma partida completa contra Cameron. Confere NPC vivo, corpo com chave, mão/realce vermelho e retirada dos dois após coletar a chave.
- `CheckAnimationGates` exercita uma porta original em animação, corrida por dois eventos de mouse e um encontro real controlado com criatura original, verificando AP/HP/turno antes, durante e depois do ataque. `CheckCalledShot` verifica a preservação da mira pelo novo gesto.

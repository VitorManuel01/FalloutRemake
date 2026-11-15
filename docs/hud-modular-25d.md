# HUD modular 2.5D com assets aprovados

Entrega em `D:\Dev\FalloutRemakeCodex`, 12/11/2026. A HUD é uma camada de apresentação 2D conectada à sessão existente; não altera regras de combate, inventário ou checkpoint.

## Arquivos e componentes

- `src/Preview/ModularHud25D.cs`: chassi, CRT/log, botões, LEDs, contadores e composição compacta/cinto.
- `src/Preview/ModularHudLayout.cs` + `ui/hud25d/layout.tres`: calibração centralizada, referência local 2172×400.
- `src/Preview/MechanicalHudButton.cs`: pressão com deslocamento e escurecimento reversíveis.
- `src/Preview/HudDigitCounter.cs`: três sprites de dígitos independentes, sem fontes para os números.
- `src/Preview/MechanicalHudHatch.cs`: abertura com portas independentes, máscara da abertura, interior e botões separados, molduras apagada/vermelha/verde.
- `src/Preview/ModularHudState.cs`: `TemplePreview.RefreshModularHud`, leitura da sessão e do combatente atual.
- `src/Preview/ModularHudActions.cs`: comandos da HUD e janelas embutidas de menu, MAP, PIP e Skilldex.
- `src/Preview/LocalMapView.cs`: planta consultiva da elevação atual.
- `src/Preview/ModularHudChecks.cs`: QA com a WorldSession e os dados originais.
- `src/Preview/HudLab.cs` + `scenes/HudLab.tscn`: laboratório independente com estado de demonstração identificado.
- `ui/hud25d/selected/sources.json`: origem, dimensões e SHA-256 das 49 cópias `USE_THIS`.

## Seleção e preservação dos PNGs

Fontes: `D:\FalloutRemakeAssets\UI\HUD_Modular_25D_pacote\HUD_Modular_25D`. A composição ativa usa exclusivamente os PNGs `USE_THIS` copiados para `ui/hud25d/selected`; as cópias coincidem com os hashes inspecionados na origem. Os PNGs anteriores em `ui/hud25d/assets` estão inativos.

O chassi aprovado tem 2172×724 pixels, com a região útil `(0,150,2172,400)`. Essa região é lida por `AtlasTexture`, sem editar o arquivo. CRT e molduras HP/AC já pertencem ao chassi aprovado. As três fatias de chassi são regiões desse mesmo PNG; a extensão horizontal acontece somente na emenda do visor de log. Botões, números, LEDs e hatch mantêm a escala uniforme. O cinto usa as tiras aprovadas; em telas estreitas, regiões das tiras são recortadas em runtime para manter os botões do mesmo tamanho.

Os dígitos têm resoluções diferentes: 0 tem 38×52; os demais são grandes recortes individuais. O 5 tem padding transparente removido em runtime com `AtlasTexture(209,0,837,1254)`. Cada contador tem três posições; valores negativos usam o primeiro espaço para um traço, pois nenhum sprite de sinal foi fornecido. O mostrador admite -99 a 999 e conserva o valor completo na tooltip fora desse intervalo.

Para a hatch, `inner_buttons_empty_for_animation_USE_THIS` é a superfície limpa; `inner_buttons_USE_THIS` já contém TURN/CMBT e não é usado na composição. As três molduras `USE_THIS` representam estados distintos. O pacote adicional `Portinhola_Fallout_25D_Corrigida` e `00_referencia_portinhola.png` serviram como referências de movimento; não substituem os PNGs selecionados.

Nenhum PNG de origem, GLB ou `.import` em `Assets/` foi alterado. Não foi utilizada geração de imagens ou modelos 3D.

## Comandos e integração

- Vermelho superior esquerdo: `CycleHudAttack` usa o ataque secundário suportado da arma; se não houver outro modo, alterna os slots de mão/arma existentes. Soco/chute e a troca de mão continuam usando os comandos do projeto.
- Grade sob INV: menu principal. Contém salvar/carregar/novo jogo, escolha de dados, escala/cinto e opções de inspeção/calibração.
- INV: `OpenBag`; em combate respeita a abertura do inventário e seu custo de AP.
- Placa central: troca de mão; textos mostram arma/ataque, mão ativa e custo/AP atuais.
- MAP: planta completa da elevação atual e posição real do jogador; não implementa mapa mundial nem descoberta progressiva.
- CHA: ficha ativa com os pontos de perícia existentes.
- PIP: relógio, nível/XP e progresso real do prólogo, com os atalhos existentes de descanso e temporizadores.
- Vermelho direito e placa Skilldex: abrem o Skilldex. O vermelho original é identificado em `gSkilldexButton`, revisão CE `e97087b`, [interface.cc:376–382](https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/interface.cc#L376).
- Skilldex: percentuais reais das oito perícias clássicas. Arrombar, Armadilhas e a janela de Primeiros socorros/Médico usam ações existentes. Furtividade, Furtar, Ciência e Reparos permanecem explicitamente desativados.
- TURN/CMBT: comandos existentes para encerrar turno/sair do combate; percepção e disponibilidade continuam sendo decididas pelo combate.

`RefreshModularHud` lê HP/AC/AP da sessão ou do jogador no combate. Existem exatamente dez lentes; o número de acesas corresponde a `min(AP atuais, AP máximos, 10)`. O contador textual preserva o AP completo acima de dez. O CRT mostra mensagens existentes de combate, exploração e interação com histórico de 80 mensagens, quebra de linha e rolagem.

A hatch mantém o interior independente das portas diagonais. Indicadores ficam vermelhos durante abrir/fechar e verdes somente ao completar a abertura. TURN/CMBT permanecem bloqueados durante o movimento, fora de combate ou fora do turno do jogador. A moldura apagada é usada ao completar o fechamento.

As janelas são embutidas, exclusivas e incluídas em `InspectorOpen`. Os antigos painéis de inspeção ficam no menu. A HUD não promove os demais ensaios desacoplados a gameplay pronto nem recria integralmente todas as telas clássicas.

## Calibração e laboratório

Edite `ui/hud25d/layout.tres` e execute a cena novamente. O inspector do recurso também expõe os campos definidos em `ModularHudLayout.cs`:

- `ScreenHeightFraction=0.145`: altura nominal de 14,5% da tela; `DefaultUserScale=1` e `ScreenOffset` ajustam tamanho e posição de todo o conjunto.
- `InventoryButton`, `MenuButton`, `WeaponModeButton`, `RightRedButton`, `SkilldexButton`, `MapButton`, `CharacterButton`, `PipButton`: retângulos locais que posicionam o visual e a área clicável juntos.
- `AttackPanel`, `AttackName`, `AttackDetails`, `AttackCost`, `LogText`: limites dos painéis e textos.
- `HitPoints`, `ArmorClass`, `DigitGap`, `ApOrigin`, `ApSize`, `ApSpacing`: posições e espaçamento dos indicadores.
- `Hatch`: posição e tamanho do módulo completo; suas folhas mantêm proporção.
- `DefaultExpanded`, `ExpandedLogWidth`: modo cinto e extensão máxima do visor; `CrtEffect` liga as scanlines discretas.

Menu e laboratório oferecem escala, cinto e limites visuais em runtime. Os ajustes do menu duram a execução; altere o recurso para mudar os padrões persistentes. Os limites dourados identificam áreas clicáveis, os cianos os demais componentes.

Abra `scenes/HudLab.tscn` e pressione F6 manualmente para o laboratório. Ele permite alterar HP/AC (inclusive negativos), gastar/recuperar AP, modos de ataque/mão, combate/turno, inserir log, escolher escala/resolução e alternar compacto/cinto/limites. Esses dados são demonstração e não acessam WorldSession nem saves.

## Verificação e limites

- Build C# sem avisos ou erros e suíte sintética de 567 grupos antes/depois.
- Laboratório `--hud-lab-test`: fontes aprovadas, três sprites por contador, dez LEDs, feedback de pressão, cliques no próprio viewport, escala, extensão local do log, hatch vermelha/verde, limites dos botões e valores negativos.
- `--modular-hud-test`: comandos reais da sessão, bloqueio modal, vermelho de ataque e troca de mão, inventário custando 4 AP, movimento gastando o restante até zero, LEDs, hatch e TURN. A criatura original é selecionada pela fixture; não é validação completa de uma campanha manual.
- A fixture abandona a luta e restaura sua posição. O checkpoint serializado permanece idêntico; o teste não grava checkpoint do jogador.
- Capturas e logs em `.local/hud-approved-lab-*` e `.local/hud-approved-world*`, gerados somente pelo runner isolado; o desktop de entrada permanece `Default`.
- Resoluções efetivas conferidas: laboratório com PNGs 1920×1080 e 2560×1440; sessão real em 1440×900 e 1280×720. `--lab-resolution`, usado pelo runner, aplica o tamanho depois da criação da janela e o teste recusa dimensões divergentes.
- F5 sem argumentos encontra os dados pela configuração local ou pela configuração do checkout principal (`TemplePreview.Startup.cs`); na ausência de configuração válida, abre o seletor de dados.
- A regressão geral anterior passou `PREVIEW_TEST_OK`, mas parou na arquitetura por GLBs de recipientes ausentes nesta worktree: `BonesRibCagePelvis`, `MS09AncientPot`, `gomorrahvase01`. Esses assets não foram alterados nesta tarefa.

Testes sem imagem: `Godot --headless --path <worktree> res://scenes/HudLab.tscn -- --hud-lab-test` e `Godot --headless --path <worktree> -- --modular-hud-test`. Para imagens, use `tools/Run-QuietGodot.ps1 ... -Check HudLab` ou `-Check ModularHud`.

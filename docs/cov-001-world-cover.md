# Cobertura experimental na WorldSession e no HUD

Origem: base `3efe15b`, branch `codex/cover-runtime`, worktree `D:\Dev\FalloutRemakeCoverRuntime`, entregue sem commit pelo implementador. O incremento foi combinado com os commits do Claude; ver [registro](integration-world-claude-2026-11-06.md). A integração posterior de [CONT-007](integration-cont-007-2026-11-06.md) acrescenta v14 e verifica entrega/save-load com COV ligado, mantendo a preferência fora do checkpoint.

- [WorldCombatCover.cs](../src/Runtime/WorldCombatCover.cs) registra um perfil por mapa, SHA-256 e elevação do ator. Recusa outra fonte, âncora divergente e mudanças durante uma luta, inclusive antes de seu fechamento. `BeginCombat` e `BeginTempleDuel` recebem o perfil apenas quando habilitado e correspondente à posição atual. Sem perfil, conservam os bloqueadores clássicos.
- As AABBs são medidas ao construir as rochas Nature. O jogo normal não lê o GLB para calcular hashes; essa proveniência permanece exclusiva dos testes. Mapa sem pedras baixas elegíveis não recebe altura inventada. Ocultar modelos/filtros não altera a proteção física, conforme o tooltip da opção.
- O HUD oferece **Cobertura experimental**, desligada por padrão. Mostra meia cobertura, quina ou bloqueio total conforme o resultado do domínio; a fórmula de acerto inclui a penalidade direta e a AC já ajustada. A opção fica indisponível em combate, durante caminhada ou inspeção. Não reconstrói nem duplica os modelos ao alternar.
- [CombatPreferences.cs](../src/Runtime/CombatPreferences.cs) persiste somente o opt-in em `.local/combat-preferences.json`, esquema próprio v1 e substituição atômica existente. Não altera preferências visuais nem checkpoints. Falha de leitura desliga a opção; falha de gravação preserva a escolha da sessão.
- Carregar a partida substitui a WorldSession; `BuildWorld` remede e reaplica a preferência ao novo objeto. Reset limpa a geometria antiga, mantendo a escolha local para a reconstrução. O carregador mantém o mapa inicial da sessão atual; o início normal continua no mapa 3.

## Evidências da origem e limites

**515 grupos sintéticos aprovados** (base 510), incluindo `WorldCombatCoverTests`: ataque real de uma WorldSession sintética com previsão/resolução coerentes, recusa de fonte estrangeira, bloqueio da troca durante luta, transição/reset, checkpoint v13 idêntico e persistência separada da preferência. Build Godot sem erros/avisos.

`--cover-runtime-test` carrega Arroyo apenas para QA, testa a opção pelo sinal real do HUD, registro de geometria na WorldSession real, gravação/releitura da preferência, SaveCheckpoint/LoadCheckpoint reais e reset/rebuild. Marcadores `COV_NATIVE_PROFILE_OK` e `COV_WORLD_PROFILE_OK`: **30 superfícies Vanilla e 31 no RPU com os três complementos**, stderr vazio. Os slots de teste são restaurados; preferências e saves do usuário não são acessados.

As suítes completas incluem a etapa adicional `godot-cover`: **24/24 aprovadas em Vanilla e RPU base**, ambas com 515 grupos e builds sem avisos/erros. Manifestos `.local/temple-validation-20261106-133631-0ebb7a0a/manifest.json` e `.local/temple-validation-20261106-134104-90edd178/manifest.json`.

O runner `Run-QuietGodot.ps1 -Check SceneReview` passou em desktop isolado, mantendo o desktop de entrada `Default` antes/depois. O controle aparece sem sobreposição nas capturas `.local/cover-ui.review-{blocking-light,responsive}.png`; nessa inspeção ele está corretamente indisponível, pois o ator está em outra elevação. Resultado `.local/cover-ui-result.json`. Essas capturas não mostram um ataque mirado com cobertura.

O ensaio de origem verificou o ataque da WorldSession em fixture sintética e a medição, o registro e a persistência da preferência no mapa real. Nesse recorte, o produtor cadastrava rochas baixas. A cobertura usa um corpo de referência fixo e captura a navegação ao iniciar cada luta.

Na origem, a suíte completa usou RPU base para evitar o script modificado de Cameron. O conjunto integrado agora inclui a política de `d716f27`: exclui Talking Heads da leitura do remake, preservando a instalação e os perfis limitados. `actemvil.int` e seu MSG voltam a vir de `rpu.dat`. Ver [decisão e evidências](rpu-mods-2026-11-06.md#decisão-posterior-do-usuário-excluir-talking-heads-da-leitura-do-remake). A revisão independente do incremento de origem foi aprovada; validação própria e parecer final da integração constam no registro acima.

## Continuidade

O ataque controlado no HUD e no runner isolado foi validado na [QA de ataque COV-001](cov-001-hud-attack.md), reunida em [integração própria](integration-cover-hud-2026-11-07.md): tentativa clássica bloqueada sem gasto versus meia cobertura com previsão/resolução/AP/munição coerentes, em Vanilla/RPU. Isso amplia a evidência anterior, sem comprovar aquisição ou custódia da pistola na campanha. Depois, ampliar os produtores altos/quinas e a percepção correspondente. A integração CONT-007 preserva os testes desta frente e acrescenta o recibo v14.

## Paredes medidas na opção da campanha

**Cobertura experimental** usa a confirmação por triângulos em duas peças do Templo. A RPU usa a quina `Corner1` da elevação 1 e o Vanilla usa a ponta `End1` voltada no eixo X da elevação 0. O registro confere o hash do MAP, a raiz original, o andar, a orientação, os limites da peça e o hash dos triângulos importados. Com o kit ativo e esses dados correspondentes, a geometria medida substitui a aproximação da mesma raiz. A política avalia as outras fontes junto da parede medida e usa a linha de tiro CE. [Seleção da peça](../src/Preview/TempleWallCoverPreview.cs) · [Registro na sessão](../src/Runtime/WorldCombatCover.cs)

O teste headless `--cover-wall-campaign-test` usa o botão de cobertura, `WorldSession.BeginCombat`, a mira e o clique do HUD. Com uma pistola e um alvo posicionados para o ensaio, a chance passou de **43% para 5% na RPU** e de **76% para 36% no Vanilla**. Cada clique usou a chance prevista e gastou 5 AP e uma bala. Carregar o checkpoint reconstruiu a fonte e reaplicou a preferência local. A igualdade dos bytes do checkpoint foi verificada após o carregamento. O teste também disparou de uma posição livre de quina e confirmou o desligamento pelo botão. [Ensaio no HUD](../src/Preview/TempleWallCampaignChecks.cs)

## Percepção 3D nas paredes validadas

Com **Cobertura experimental**, `CritterSight.Sees` aplica alcance, direção, Sneak e linha clássica antes dos três raios do corpo de referência. As paredes medidas podem ocultar o alvo quando bloqueiam todos os raios. A interseção é testada ao longo do segmento, inclusive quando a parede fica longe do alvo. A mesma confirmação atende ao início automático e manual, à entrada tardia na luta, ao despertar de combatentes e ao registro de novos inimigos no desfazer movimento. [Detecção](../src/Runtime/CritterSight.cs) · [Raios do corpo](../src/Geometry/CompoundCover.cs)

| Perfil | Três raios bloqueados | Lateral exposta e inimigo percebe o jogador |
| --- | --- | --- |
| RPU | `15511 → 17310` | `15916 → 17310` |
| Vanilla | `12271 → 12870` | `12273 → 12870` |

`--cover-wall-corner-test` verifica a detecção pelos caminhos reais de `WorldSession` com poses isoladas e criaturas dos PROs originais. Nas testemunhas de ocultação total, o CE já vetava a visão. A suíte sintética isolou o veto adicional com a linha CE livre e verificou a entrada tardia, o alcance, a direção, Sneak e as portas clássicas. O relatório de parede **Schema 4** registra os raios e o estado de percepção em `Perception`. [Ensaio no Templo](../src/Preview/TempleWallPerceptionChecks.cs)

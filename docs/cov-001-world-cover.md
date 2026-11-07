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

O ensaio headless não comprova uma arma de fogo obtida normalmente nessa campanha. O ataque da WorldSession é comprovado em fixture sintética; no mapa real são comprovados medição, registro e ciclo de preferências/save/load. O produtor atual cadastra **rochas baixas**: cobertura total/quinas continuam disponíveis no domínio para fontes explícitas, sem produtor de paredes altas integrado. Corpo de referência fixo e snapshot da navegação ao iniciar cada luta permanecem limitações. A detecção de encontros em `WorldCombat.FindEncounter` ainda usa `CritterSight.Sees` e a navegação clássica; este incremento não acrescenta percepção 3D sobre pedras baixas.

Na origem, a suíte completa usou RPU base para evitar o script modificado de Cameron. O conjunto integrado agora inclui a política de `d716f27`: exclui Talking Heads da leitura do remake, preservando a instalação e os perfis limitados. `actemvil.int` e seu MSG voltam a vir de `rpu.dat`. Ver [decisão e evidências](rpu-mods-2026-11-06.md#decisão-posterior-do-usuário-excluir-talking-heads-da-leitura-do-remake). A revisão independente do incremento de origem foi aprovada; validação própria e parecer final da integração constam no registro acima.

## Continuidade

O ataque controlado no HUD e no runner isolado foi validado na [QA de ataque COV-001](cov-001-hud-attack.md), reunida em [integração própria](integration-cover-hud-2026-11-07.md): tentativa clássica bloqueada sem gasto versus meia cobertura com previsão/resolução/AP/munição coerentes, em Vanilla/RPU. Isso amplia a evidência anterior, sem comprovar aquisição ou custódia da pistola na campanha. Depois, ampliar os produtores altos/quinas e a percepção correspondente. A integração CONT-007 preserva os testes desta frente e acrescenta o recibo v14.

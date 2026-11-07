# Cobertura experimental na WorldSession e no HUD

Base `3efe15b`; branch `codex/cover-runtime`, worktree `D:\Dev\FalloutRemakeCoverRuntime`. Alterações locais, sem commit ou integração. CONT-007/checkpoint v14 permanecem separados.

- [WorldCombatCover.cs](../src/Runtime/WorldCombatCover.cs) registra um perfil por mapa, SHA-256 e elevação do ator. Recusa outra fonte, âncora divergente e mudanças durante uma luta, inclusive antes de seu fechamento. `BeginCombat` e `BeginTempleDuel` recebem o perfil apenas quando habilitado e correspondente à posição atual. Sem perfil, conservam os bloqueadores clássicos.
- As AABBs são medidas ao construir as rochas Nature. O jogo normal não lê o GLB para calcular hashes; essa proveniência permanece exclusiva dos testes. Mapa sem pedras baixas elegíveis não recebe altura inventada. Ocultar modelos/filtros não altera a proteção física, conforme o tooltip da opção.
- O HUD oferece **Cobertura experimental**, desligada por padrão. Mostra meia cobertura, quina ou bloqueio total conforme o resultado do domínio; a fórmula de acerto inclui a penalidade direta e a AC já ajustada. A opção fica indisponível em combate, durante caminhada ou inspeção. Não reconstrói nem duplica os modelos ao alternar.
- [CombatPreferences.cs](../src/Runtime/CombatPreferences.cs) persiste somente o opt-in em `.local/combat-preferences.json`, esquema próprio v1 e substituição atômica existente. Não altera preferências visuais nem checkpoints. Falha de leitura desliga a opção; falha de gravação preserva a escolha da sessão.
- Carregar a partida substitui a WorldSession; `BuildWorld` remede e reaplica a preferência ao novo objeto. Reset limpa a geometria antiga, mantendo a escolha local para a reconstrução. O carregador mantém o mapa inicial da sessão atual; o início normal continua no mapa 3.

## Evidências e limites

**515 grupos sintéticos aprovados** (base 510), incluindo `WorldCombatCoverTests`: ataque real de uma WorldSession sintética com previsão/resolução coerentes, recusa de fonte estrangeira, bloqueio da troca durante luta, transição/reset, checkpoint v13 idêntico e persistência separada da preferência. Build Godot sem erros/avisos.

`--cover-runtime-test` carrega Arroyo apenas para QA, testa a opção pelo sinal real do HUD, registro de geometria na WorldSession real, gravação/releitura da preferência, SaveCheckpoint/LoadCheckpoint reais e reset/rebuild. Marcadores `COV_NATIVE_PROFILE_OK` e `COV_WORLD_PROFILE_OK`: **30 superfícies Vanilla e 31 no RPU com os três complementos**, stderr vazio. Os slots de teste são restaurados; preferências e saves do usuário não são acessados.

As suítes completas incluem a etapa adicional `godot-cover`: **24/24 aprovadas em Vanilla e RPU base**, ambas com 515 grupos e builds sem avisos/erros. Manifestos `.local/temple-validation-20261106-133631-0ebb7a0a/manifest.json` e `.local/temple-validation-20261106-134104-90edd178/manifest.json`.

O runner `Run-QuietGodot.ps1 -Check SceneReview` passou em desktop isolado, mantendo o desktop de entrada `Default` antes/depois. O controle aparece sem sobreposição nas capturas `.local/cover-ui.review-{blocking-light,responsive}.png`; nessa inspeção ele está corretamente indisponível, pois o ator está em outra elevação. Resultado `.local/cover-ui-result.json`. Essas capturas não mostram um ataque mirado com cobertura.

O ensaio headless não comprova uma arma de fogo obtida normalmente nessa campanha. O ataque da WorldSession é comprovado em fixture sintética; no mapa real são comprovados medição, registro e ciclo de preferências/save/load. O produtor atual cadastra **rochas baixas**: cobertura total/quinas continuam disponíveis no domínio para fontes explícitas, sem produtor de paredes altas integrado. Corpo de referência fixo e snapshot da navegação ao iniciar cada luta permanecem limitações. A detecção de encontros em `WorldCombat.FindEncounter` ainda usa `CritterSight.Sees` e a navegação clássica; este incremento não acrescenta percepção 3D sobre pedras baixas.

Nesta branch, o RPU com complementos passa no ensaio específico de cobertura; a validação narrativa completa ainda encontra o script modificado de Cameron. O usuário escolheu a política do Claude que exclui Talking Heads da leitura do remake, preservando a instalação; o filtro já existe em `d716f27` e sua integração aqui está pendente. Ver [decisão e evidências](rpu-mods-2026-11-06.md#decisão-posterior-do-usuário-excluir-talking-heads-da-leitura-do-remake). Revisão independente deste incremento pendente por indisponibilidade de cota dos subagentes; não está autorizado um commit pelo implementador.

## Continuidade

Combinar a correção de perfil RPU do Claude com este incremento, preservar todos os testes, validar diretamente a instalação RPU e submeter os diffs à revisão independente antes da integração. Depois, ampliar os produtores de geometria para fontes altas/quinas. A integração futura de CONT-007 deve combinar os dois conjuntos de testes e preservar os checkpoints existentes.

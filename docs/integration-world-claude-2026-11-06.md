# Integração de COV-001, criaturas, props e perfil RPU

Preparada em `D:\Dev\FalloutRemakeIntegracao` (`integration/work`), combinando main `3efe15b3634ac9b813249001901df2c27b8f290b`, Claude `e6fab5b934f2cb9a72542890cdcceb8c09a76799` e a entrega sem commit de `codex/cover-runtime`. O merge preserva `d716f27`, `002b1be` e `e6fab5b` como ancestrais. A promoção da main é por fast-forward após revisão independente; sem push.

- **COV-001:** opt-in no HUD para rochas baixas medidas, preferência local separada, identidade mapa/hash/elevação, congelamento durante a luta e reconstrução após load/reset. Default clássico; checkpoints v13 preservados. Percepção e produtores altos/quinas permanecem limitações; [contratos](cov-001-world-cover.md).
- **RPU:** exclui `talking_heads*` da carga e informa `SkippedMods`. O probe `.local/combined-rpu-profile.json` confirma 10 mods ativos e os três complementos excluídos; `actemvil.int` e `.msg` vêm de `rpu.dat`, com o hash de programa original esperado. Nenhum perfil limitado foi relaxado.
- **Criaturas e props:** modelos estáticos de formigas/radscorpions, orientação ao deslocar e cadáveres; props do kit, potes, vaso e ossos; bloqueadores nativos invisíveis mantêm sua colisão/seleção. Não há animação de locomoção/ataque. Navegação e IDs originais preservados.
- **Transferência:** merge sem commit do Claude e aplicação 3-way do diff COV, com novos arquivos copiados por manifesto/hash. `SelfTests` mantém o teste de filtro RPU e os dois grupos de cobertura. CONT-007/checkpoint v14 continuam separados.

## Dependências locais

O manifesto `.local/claude-asset-review.json` relaciona **53 arquivos de assets ausentes e 27 caches importados**, copiados byte a byte da origem: Creatures (22), Containers (30) e sidecar do baú do kit (1). Nenhum asset existente divergente foi sobrescrito; não houve regeneração de GLB ou `.import`. Esses arquivos não entram no Git.

O índice UID de origem tem contagem inconsistente; ele não foi copiado. Foram acrescentados somente **27 UIDs dos sidecars revisados** ao destino, preservando suas **432 entradas anteriores** (total 459). Relatório `.local/uid-integration-merge.json`, com backup e hashes. O formato foi conferido no [ResourceUID do Godot](https://raw.githubusercontent.com/godotengine/godot/master/core/io/resource_uid.cpp); o helper local verifica round-trip e preservação de todas as entradas. A promoção da principal usa o mesmo processo e um relatório próprio.

Na principal, os 80 hashes de assets/caches foram conferidos contra a cópia validada da integração. Dois caches derivados antigos divergiam: receberam backup individual antes da atualização; nenhum GLB ou sidecar existente divergente foi sobrescrito. Relatórios `.local/main-dependency-promotion.json` e `.local/uid-main-merge.json` na integração; o índice da principal também preservou 432 entradas e recebeu somente 27 novas.

Os arquivos de configuração da instalação RPU são conferidos contra `.local/installed-rpu-config-before.json`. Não foram desativados mods na instalação.

## Validações próprias

- Antes da montagem: **510 grupos**; após combinar as frentes: **515 grupos aprovados** pelo comando sintético canônico; logs `.local/world-claude-{baseline,after}.log`.
- Vanilla: **24/24 etapas aprovadas**; manifesto `.local/temple-validation-20261106-155104-fc5b8e48/manifest.json`.
- RPU instalado: **24/24 etapas aprovadas**, diretamente na instalação com a lista de mods atual; manifesto `.local/temple-validation-20261106-155507-a7e69413/manifest.json`.
- Ambas as suítes confirmam **515 grupos**, builds sem erros/avisos, stderr Godot vazio e os marcadores de criaturas/props nas três elevações. `COV_WORLD_PROFILE_OK` confirma 30 fontes Vanilla/31 RPU e o ciclo de preferências/save/load.
- A captura isolada revelou uma descrição antiga de "base vermelha" sob a luz, substituída pela descrição física neutra do objeto. Essa correção de duas strings foi a única alteração C# posterior às suítes completas. Depois dela, os **515 grupos**, o build sem avisos/erros e `Run-QuietGodot.ps1 -Check SceneReview` passaram novamente; logs `.local/world-claude-final-{synthetic,build}.log` e `.local/world-claude-ui-final-result.json`.
- A inspeção das capturas `.local/world-claude-ui-final.review-{responsive,blocking-light}.png` confirma o controle de cobertura sem sobreposição e a descrição corrigida. O desktop de entrada permaneceu `Default` antes/depois. Não foram enviados comandos às instâncias do usuário.
- O validador exige `CREATURE_MODELS_LAYER_OK`, `TEMPLE_PROPS_LAYER_OK`, `COV_NATIVE_PROFILE_OK` e `COV_WORLD_PROFILE_OK`, além das verificações anteriores.
- Revisões independentes das duas origens aprovadas por `inspect_cover_integration` e `review_claude_integration`. O commit depende também da revisão final do conjunto staged e das evidências próprias; parecer e hashes finais em `.local/world-claude-integration-manifest.json`.

Todos os testes de jogo usam `--headless` ou o runner em desktop isolado. Headless não comprova fidelidade visual. A validação de ataque WorldSession é sintética; no mapa real são comprovados geometria/registro e ciclo de preferências/save/load.

Ressalva P3 não bloqueante da revisão: o ramo `Barrier` de `EntityDescription` ainda descreve placas/contornos vermelhos quando o kit esconde os bloqueadores técnicos. Alinhar essa descrição ao modo de arquitetura em uma revisão de apresentação; navegação e seleção não dependem desse texto.

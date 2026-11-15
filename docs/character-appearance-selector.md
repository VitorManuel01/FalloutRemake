# Retratos, modelos jogáveis e base do seletor de aparências

Integração na worktree `D:\Dev\FalloutRemakeCodex`, em 14/11/2026. Os três PNGs anexados pelo usuário são as imagens ativas de Narg, Chitsa e Mingan no seletor. As cópias em `ui/characters/portraits/` são idênticas aos anexos. Hashes, origem, tamanho e região de apresentação constam de [appearances.json](../ui/characters/appearances.json).

## Identidade e apresentação

`CharacterAppearanceCatalog` associa `premade/combat.gcd`, `premade/stealth.gcd` e `premade/diplomat.gcd` a Narg, Mingan e Chitsa. A associação usa o caminho GCD original, sem depender do nome editável. As imagens ocupam a área interna do monitor, com uma região de 1672×707 a partir do topo. A proporção corresponde aos 584×247 pontos do monitor; o PNG original permanece inteiro e inalterado. Os textos são desenhados sobre o fundo escuro do retrato.

O mesmo catálogo escolhe o GLB mundial em `CreatureModels` e o modelo de `CharacterModelPreview` na ficha. A modificação do premade mostra o respectivo modelo como referência. Miniatura e prévia lateral compartilham o viewport: clique abre/recolhe, arraste gira. A lateral começa oculta. A prévia nunca altera o ator ou a câmera do mundo.

Narg continua usando o export aprovado anteriormente. As novas fontes são `Chitsa/fo4_npc/Chitsa_game.glb` e `Mingan/fo4_npc/Mingan_game.glb` em `D:\FalloutRemakeAssets\Characters`, documentadas pelo Claude até `dfbeb70`. São cópias exatas, sem nova exportação ou alteração de malhas. Ambos têm 144 joints, 21 animações e quatro anexos de lança. Cada arquivo e sidecar possui hash, tamanho, destino e procedência em [world-models.json](../ui/characters/world-models.json). O preparo reproduzível é `tools/Stage-Fo4WorldModels.ps1`, seguido de importação Godot headless.

A seleção do premade, incluindo save/load, determina o modelo sem mudar o checkpoint v14. Todos continuam recebendo uma lança inicial na mochila, sem equipar. Nenhum dado clássico ou regra de ficha foi modificado. A HUD `USE_THIS` e os containers estão fora desta alteração.

## Escolha dos personagens customizados

As **30 definições reais** de `ChosenOnePresets/presets_resolved.json` agora estão vinculadas à entrega final `chosen_one_presets.json` do Gemini: 15 masculinas e 15 femininas. As lacunas da numeração original e os IDs previamente cadastrados foram preservados. Cada entrada pronta aponta para `Assets/Characters/ChosenOne/<PresetId>.glb`, cópia exata do export `_game.glb`, acompanhada dos eventos `.clips.json`. Não se usam os exports de rest pose.

As setas inferiores percorrem os 15 modelos do sexo selecionado, com retorno circular e contador `01/15`. A troca de sexo mantém a posição da opção. Arrastar a miniatura gira o modelo; clicar abre ou fecha a prévia grande compartilhada. A área superior não introduz seleção de raça. MODIFY conserva a aparência do premade até o usuário escolher um preset ou trocar de sexo.

`PlayerCharacter.AppearanceId` é uma identidade cosmética opcional, validada independentemente do Godot por `CharacterAppearanceIdentity`. O campo opcional no `SavedCharacter` mantém o checkpoint v14 e o formato antigo quando nulo. A mesma resolução do catálogo alimenta miniatura, ficha, inventário e ator no mundo; os atributos, os IDs GCD e as regras de criação permanecem independentes da aparência. Saves antigos sem o campo conservam a apresentação anterior. Valores desconhecidos, caminhos de arquivos e combinações incompatíveis de gênero são recusados no restore.

Origem, hashes SHA256, bytes, roupas, 144 ossos e os 21 clipes de cada export estão em [custom-models.json](../ui/characters/custom-models.json). O preparo reproduzível é [Stage-ChosenOneModels.ps1](../tools/Stage-ChosenOneModels.ps1), que valida os 60 arquivos antes da cópia e preserva backups de destinos divergentes. A entrega usa o mesmo normalizador FO4 e os eventos existentes de lança por mão, sem reconstruir malhas ou animações.

## Validação

Entrega dos 30 modelos (14/11/2026):

- `.local/custom-models-stage.log`: preparo validado por hash e execução idempotente (60 arquivos inalterados).
- `.local/custom-models-import.log`: importação dos 30 GLBs com editor headless.
- `.local/custom-models-build.log`: compilação sem avisos ou erros.
- `.local/custom-models-domain.log` e `.local/custom-models-after.log`: 586 grupos sintéticos aprovados, incluindo cinco novos grupos sobre identidade cosmética, legado, corrupção, progressão e roundtrip dos 30 presets.
- `.local/custom-models-headless.log`: `CUSTOM_APPEARANCE_TEST_OK`, clique nativo na seta, 30 rigs de criação com 144 ossos e 21 clipes, troca de sexo e navegação circular. Os primeiros e últimos presets de ambos os sexos são confirmados pela janela de criação, entram no mapa, recebem a lança inicial e preservam o modelo no save/load. O último masculino e feminino exercitam sacar/guardar/atacar com lança nas duas mãos. Essa verificação de ator no mapa cobre quatro presets; os 30 têm validação de rig/animações no seletor e de persistência no domínio.
- `.local/custom-models-visual.json`: cenário completo aprovado em desktop isolado a 1440×900, sem alteração do desktop de entrada; capturas da criação masculina/feminina, expansão/arraste e dos atores no mundo.
- `.local/custom-models-interface-regression.log`: `INTERFACE_ASSETS_TEST_OK`; regressão das telas, criação e callbacks existentes após ativar os 30 presets.

Evidências anteriores dos premades e da interface:

- `.local/selector-portraits-layout.json`: três retratos e respectivas prévias de modificação aprovados em desktop isolado, com clique/arraste e preservação do checkpoint/câmera.
- `.local/selector-world-models.json`: Narg, Mingan e Chitsa efetivamente instanciados no mapa, esqueleto/clips/eventos e sacar/guardar/atacar com lança nas duas mãos; combate e inventário existentes aprovados.
- `.local/selector-models-build.log`: compilação .NET.
- `.local/selector-models-before.log` e `selector-models-after.log`: **571 grupos sintéticos aprovados antes e depois**.
- `.local/selector-interface-final.json`: regressão completa das interfaces e callbacks aprovada em 1440×900, incluindo criação, progressão e continuidade do Templo/Arroyo. Hashes de todos os assets `USE_THIS` preservados.
- `.local/selector-layout-1280.json`: enquadramento, três retratos, prévias e controles pendentes aprovados em 1280×720. Os desktops de entrada permaneceram inalterados em todas as capturas.
- `.local/selector-world-headless-final.log`: os três personagens e a aparência provisória sobrevivem a salvar, trocar para neutro e carregar, com uma única lança inicial; clips das duas mãos e checks existentes de combate/save aprovados. Nenhuma mudança de schema do checkpoint.

Limite da fonte feminina documentado pelo Claude: caminhada aproximadamente 11% mais curta e clips de lança ainda derivados dos masculinos. Esta integração reutiliza o resultado aprovado, sem refazer suas animações.

# Correção de rigging de Cameron e Narg

## Escopo e entradas

Processamento local em Blender 5.2.2 LTS e validação no Godot 4.7.2 Mono,
sem abrir janelas no desktop ativo. Esta entrega trata dos assets; não promove
os personagens a gameplay integrado.

- Canônico: `D:\FalloutRemakeAssets\Characters\BaseHumanMale\BaseHumanMale.glb`.
- Fontes: `Characters\Cameron\cameron_raw.glb` e `Characters\Narg\narg_raw.glb`
  sob `D:\FalloutRemakeAssets`.
- Saídas: `Characters\Cameron\Cameron.glb` e `Characters\Narg\Narg.glb`.
- Fontes, instalação clássica e `Assets/` do jogo não são modificados.

## Diagnóstico verificado

O pipeline anterior em
`C:\Dev\FalloutAssetPipeline\tools\build_rigged_character.py` mantinha o
modificador Armature da referência durante a transferência `NEAREST`.
A importação deixa `Attack_Spear_1` ativo; assim a referência avaliada estava
em combate, embora o cálculo de alinhamento usasse vértices em repouso.

O rig fornecido tem 143 ossos e 13 animações. Seus nomes reais incluem
`Root`, `COM`, `Pelvis`, `Arm_*` e `Leg_*`; não existe um osso chamado
`Bip01` nesse GLB. `SPINE1/SPINE2` e `Spine1/Spine2` são cadeias distintas.
Os inverse binds originais são coerentes com a rest pose.

Coordenadas canônicas no Blender, Z para cima, frente +Y:

| Pivô | Coordenadas aproximadas |
| --- | --- |
| Ombros | `(±12,67; -3,76; 105,22)` |
| Cotovelos | `(±26,21; -2,73; 93,46)` |
| Punhos | `(±38,12; 7,71; 83,98)` |
| Quadris | `(±6,62; 0; 68,91)` |
| Joelhos | `(±10,4; -1,1; 37,57)` |
| Tornozelos | `(±12,67; -5,93; 6,08)` |

Braços superiores ficam aproximadamente 40,9° abaixo da horizontal;
antebraços, 30,9°, também avançando em +Y. Os `bone.tail` importados são
frequentemente auxiliares muito curtos, e não representam o comprimento
anatômico. As malhas Tripo estavam voltadas para -Y.

## Implementação

- [Correct-CharacterRig.py](../tools/Correct-CharacterRig.py): solda duplicatas
  de vértices mantendo UVs de loops, decima para 50.000 triângulos e aplica
  rotação de 180° em Z. Ajusta a geometria por interpolação biharmônica entre
  marcos anatômicos de origem e pivôs de destino. Os marcos Tripo são
  estimativas técnicas inspecionadas visualmente; os destinos são lidos dos
  ossos canônicos. A escala de saída permanece a do rig original.
- **Método final:** `ARMATURE_AUTO` em um proxy descartável, em **REST**, com
  50 ossos deformantes anatômicos, incluindo dedos. Os tails desse proxy
  seguem pivôs consecutivos; controles, helpers e `neutral_bone` ficam fora
  do solver. O proxy é removido e os grupos são vinculados por nome ao rig
  original. Nenhum tail, eixo ou contrato do esqueleto final é modificado.
- Pesos positivos normalizados com até quatro influências. Narg recebe seis
  passagens adicionais de suavização pela conectividade, com ponderação por
  comprimento de arestas, seguidas de limitação e renormalização.
- A transferência projetiva foi investigada e rejeitada na revisão: além
  das contaminações de saiote/mãos, a anatomia volumosa sobrepunha envelopes
  de braço/torso e produzia alongamentos. Não é o método da entrega final.
- [CharacterRigGlb.py](../tools/CharacterRigGlb.py): enxerta a nova malha no
  grafo original, recalcula inverse binds e conserva os bytes dos samplers das
  13 animações. Remove dados binários sem referências. Compara hashes dos
  samplers, nomes, transforms e arestas da hierarquia dos nós preservados
  após gravar e reabrir.

Não há simulação de tecido/cabelo: essas partes usam skinning. As poses
canônicas de dedos também não constituem uma reconstrução manual individual
dos dedos gerados pelo Tripo.

## Validação e evidências

[Validate-CharacterRig.gd](../tools/Validate-CharacterRig.gd) importa o GLB em
runtime, verifica `Skin`, 143 binds/ossos, ligação ao `Skeleton3D`, orçamento de
triângulos, pesos e compatibilidade entre rest pose e inverse binds. Avalia
skinning linear em CPU usando as poses efetivamente reproduzidas pelo
`AnimationPlayer`, sem depender do renderer headless.

São 61 amostras em cada `Attack_Unarmed_1` e `Attack_Spear_1`, e nove em cada
uma das outras 11 animações: 221 poses por personagem. As verificações
reprovam coordenadas não finitas, raio em relação à pelve ≥160, arestas ≥30
ou alongamento de arestas ≥12 vezes (arestas originais maiores que 0,20).
Esses limites são critérios numéricos de detecção, não prova de ausência de
interpenetração ou de perfeição artística.

Os relatórios JSON, hashes, logs e renders de revisão ficam em
`.local/character-rigging/` durante a execução e são copiados para o diretório
de evidências junto aos assets na entrega. Cada GLB tem relatórios
`.preservation.json` e `.godot-validation.json`.

Reprodução, para cada personagem:

```powershell
& $blenderRig --background --factory-startup --python tools/Correct-CharacterRig.py -- --name Narg --work $rigWork
& $blenderPython tools/CharacterRigGlb.py --base $canonicalRig --stage "$rigWork/Narg_stage.glb" --out "$rigWork/Narg.glb"
& $godotRig --headless --path $rigWork --script "$PWD/tools/Validate-CharacterRig.gd" -- "$rigWork/Narg.glb"
```

`$rigWork` deve conter um `project.godot` mínimo. As variáveis apontam aos
executáveis e caminhos locais informados na tarefa. Não é necessário abrir
o editor nem alterar o projeto principal. O validador recusa execuções sem
modelo; acrescente `--no-report` após `--` para apenas ler os modelos, sem
gravar os relatórios junto aos GLBs.

## Resultado entregue

Validação repetida nos caminhos definitivos: `CHARACTER_RIG_VALIDATION_OK []`.

| Personagem | Triângulos | Vértices importados | Tamanho | Maior alongamento de aresta, 13 clips |
| --- | ---: | ---: | ---: | ---: |
| Cameron | 50.000 | 30.727 | 6.312.960 bytes | 7,478× |
| Narg | 50.000 | 31.188 | 6.777.724 bytes | 5,734× |

Ambos: `Skin=true`, 143 ossos, 143 binds, 13 animações com os dados dos samplers
preservados por comparação de hashes, zero vértices sem peso, 221 poses avaliadas e zero
falhas. O maior erro dos inverse binds contra a rest pose foi `0,0000432`.
As três imagens PBR de cada personagem são idênticas byte a byte às fontes.
O número de vértices aumenta no glTF por divisões de UVs/normais.

Em combate:

| Personagem | Clip | Amostras | Maior aresta | Maior razão de alongamento |
| --- | --- | ---: | ---: | ---: |
| Cameron | Attack_Unarmed_1 | 61 | 7,057 | 6,169× |
| Cameron | Attack_Spear_1 | 61 | 7,433 | 6,706× |
| Narg | Attack_Unarmed_1 | 61 | 9,014 | 4,810× |
| Narg | Attack_Spear_1 | 61 | 9,615 | 4,782× |

Os pesos do GLB somam um dentro de `1e-5`. A representação de malha importada
pelo Godot quantiza os pesos; a verificação runtime admite erro de `1e-4`.

Evidências permanentes:
`D:\FalloutRemakeAssets\Characters\RiggingValidation-20261106\`.
O manifesto contém hashes SHA-256 dos GLBs entregues e dos backups anteriores.
Os backups ficam na subpasta `backups\20261106T221109Z\`.

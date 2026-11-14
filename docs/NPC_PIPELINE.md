# Pipeline de NPCs humanos 3D (Fallout 4 → Blender → Godot)

Guia operacional para qualquer agente criar um NPC humano do remake. Estado: **prova de conceito validada com o
Cameron** (2026-11-12), isolada em `prototypes/npc_pipeline/`; **não integrada ao gameplay**. Resultados, limites e
pendências estão em [NPC_PIPELINE_REPORT.md](NPC_PIPELINE_REPORT.md).

## 1. Ideia central

| Camada | Vem de | Compartilhada? |
|---|---|---|
| Corpo, mãos, esqueleto de 144 ossos | `BaseHumanMale.blend` (Fallout 4) | sim, por todos os homens |
| Rosto, cabelo, olhos, boca | FaceGen exportado pelo Creation Kit a partir de um registro `NPC_` | não: é o que individualiza |
| Roupas | Tripo3D (ou outra fonte), ajustadas e skinadas ao **mesmo** esqueleto | por peça |
| Armas | modelo independente preso a `BoneAttachment3D` | por arma |
| Animações | `AnimationLibrary` por classe de arma (`Unarmed`, `Spear`, …) | sim, por todos os NPCs |

O GLB de cada NPC sai **sem animações**. Um NPC pode usar uma biblioteca quando a assinatura do esqueleto
(`skeleton.rest_sha1` em `<id>.npc.json` e em `Human_<Lib>.animlib.json`) é igual.

## 2. Onde está cada coisa

- Ferramentas: `D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\`
- Biblioteca externa (fora do Git): `D:\FalloutRemakeAssets\Characters\`
  - `BaseHumanMale\` corpo-base e 45 animações originais · `_AnimationLibraries\` fontes e GLBs das bibliotecas
  - `_Garments\<peça>\` roupas ajustadas · `<Npc>\fo4_npc\` saída por NPC · `<Npc>\reference_fo2\` referências do FO2
- Godot (este repositório): `prototypes/npc_pipeline/` (scripts) e `Assets/Characters/NpcPipeline/` (GLBs e
  bibliotecas `.res`, ignorados pelo Git por derivarem de dados do Fallout 4)

## 3. Criar um NPC (comando único)

```powershell
D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\New-FalloutNpc.ps1 `
  -Spec  D:\FalloutRemakeAssets\Characters\<Npc>\fo4_npc\<npc>.npc_spec.json `
  -Build D:\FalloutRemakeAssets\Characters\<Npc>\fo4_npc\<npc>.build.json `
  -GodotProject D:\Dev\FalloutRemakeClaude
```

Etapas executadas (cada uma também roda sozinha):

| # | Etapa | Ferramenta | Automática? |
|---|---|---|---|
| 0 | Referências do FO2 (PID, arte, FRMs, texto) | `tools/TempleInspector` + exportação de FRM | sim; **a leitura visual do sprite é humana/IA com visão** |
| 1 | Registro `NPC_` num `.esp` próprio | `make_npc_plugin.py --spec` | sim |
| 2 | FaceGen (NIF + `_d/_msn/_s.tga`) | `Export-FaceGen.ps1 -Plugin` (CK por linha de comando, desktop isolado, ~80 s) | sim |
| 3 | Montagem corpo + rosto + roupas → `.blend`, `.glb`, `.npc.json` | `build_npc.py --config` | sim |
| 4 | Prancha de conferência | `render_preview.py` | sim; **aprovar a prancha é humano** |
| 5–6 | Cópia para `Assets/` e validação headless | `npc_demo.tscn` | sim |

### `<npc>.npc_spec.json` (aparência)
`plugin`, `edid`, `full_name`, `template_npc` (EDID de um NPC do `Fallout4.esm` usado como ponto de partida),
`remove_head_parts`, `replace_head_parts`, `hair_color` (EDID de `CLFM`), `skin_tone_preset` (1–13),
`weight` `[magro, musculoso, gordo]`, `morph_overrides`. Para listar candidatos:
`python fo4_plugin.py "<Data>\Fallout4.esm" npc-list <regex>` e `npc-dump <EDID>`.

### `<npc>.build.json` (montagem)
`id`, `base_blend`, `facegen_nif`, `hair_color` `[r,g,b]`, `body_tint` (`"auto"` ou RGB), `outfit` (lista de
`<peça>.garment.json`), `drop_shapes`, `export_morphs`, `out_dir`.

### Rosto feito à mão no Creation Kit
O ajuste fino do rosto é trabalho de artista. Abra o `.esp` no CK, edite o ator, salve, e rode o comando com
`-SkipCreationKit` depois de exportar (Ctrl+F4 no CK ou `Export-FaceGen.ps1`). O restante do fluxo não muda.

**O que o Creation Kit faz e não faz:** ele *edita o registro* e *assa o rosto* (geometria esculpida + texturas com
tom de pele, sujeira, sobrancelhas). Ele **não** exporta corpo, esqueleto, animações nem um personagem completo.

## 4. Roupas (Tripo3D → peça skinada)

```powershell
blender --background <BaseHumanMale.blend> --python fit_garment.py -- --id <Peça> --garment <tripo.glb> `
  --fit-bbox --offset 0.6 --out-dir D:\FalloutRemakeAssets\Characters\_Garments\<Peça> `
  --save-blend D:\FalloutRemakeAssets\Characters\_Garments\<Peça>\<Peça>_fit.blend `
  --frames-from <HumanAnimations_spear.blend> --actions Spear_Walk,Spear_Attack_Thrust
```

Faz: descarta esqueleto/pesos da peça → alinhamento grosseiro (`--fit-bbox`) → folga sobre a pele (Shrinkwrap) →
pesos transferidos do corpo (4 influências, normalizados) → lista de faces do corpo que podem ser ocultadas →
medição de clipping em repouso e em animação → `<Peça>.glb` + `<Peça>.garment.json`. Liste o `.garment.json` em
`outfit` do build: a peça é anexada e as faces cobertas do corpo são removidas.
**Humano:** gerar a peça no Tripo, conferir a prancha, retocar pesos em dobras difíceis (axilas, virilha).

## 5. Animações

1. Importar HKX do FO4: `ba2_extract.py get` + `import_fo4_animations.py --catalog` (root motion e marcadores preservados).
2. Animações autorais fiéis ao FO2: `author_spear_animations.py` (corpo de clipes do FO4 + braço por IK analítico,
   `arm_rig.py`, seguindo a trajetória dos FRMs; eventos `AttachHand`/`AttachBack`/`HitFrame` como marcadores).
   O script **reprova sozinho** (`SPEAR_METRICS_FAILED`) se o punho dobrar ou torcer além do que os animadores do FO4
   fazem, se a lança atravessar o corpo, sair do alcance, saltar na troca mão↔costas ou o cabo sair do chão.
   Use `--only <clipes>` para iterar rápido (~10 s) e leia `per_frame`/`penetration_frames` no `.metrics.json`.
3. Exportar bibliotecas: `export_animation_library.py --spec libraries.json` → `Human_<Lib>.glb` + `.animlib.json`.
4. Converter para Godot: `godot --headless --script res://prototypes/npc_pipeline/build_animation_libraries.gd -- --src <pasta>`.
5. GLB para visualizar um NPC com as animações (fora do jogo): `export_preview_glb.py --anim-blend … --spec … --out …`.

**Lições da v1 (não repetir):** "importou e o estado mudou" não prova que a animação está boa. Meça o braço
(`probe_arm.py`) contra os clipes originais; encaixe armas pela linha central da haste (`weapon_fit.py`,
`weapon_profile.py`), nunca pelo centro da caixa; desenhe as poses para a haste cruzar o antebraço (a pegada do FO4
é perpendicular); confira closes da mão, não só o corpo inteiro. Golpes: anime o corpo inteiro por IK (`build_body_action`) a partir das poses do FRM, oriente pelo osso
`Root` (não pelo quadril), deixe o otimizador escolher a mão nas poses intermediárias (`refine_keys`) e julgue o punho
pelo limite dos golpes do FO4. Antes de pedir uma pose, use `probe_reach.py` para saber se a mão do FO4 a faz. Mantenha a linha de base de calibração fixa.
Partes penduradas de armas (fitas) saem numa cópia derivada (`strip_weapon_parts.py`), nunca no original.

Nomes: `Unarmed_Idle/Walk/Run/CombatIdle/Attack_Punch/Hit/Death/Dialogue`,
`Spear_Idle/Idle_Fidget/Walk/Run/Equip/Unequip/Attack_Thrust` (`*_Idle_Fidget` = gesto ocasional; o `NpcActor` o toca a cada 6–14 s parado, como o idle completo do FRM no FO2). Nova classe de arma = novo bloco em `libraries.json`, novos
estados em `NpcActor._build_state_machine` e (se preciso) um script de autoria análogo ao da lança.

**Regra de fidelidade:** antes de criar uma animação, exporte os FRMs do grupo da arma (`?A` idle, `?B` andar,
`?C` sacar, `?D` guardar, `?F` estocada…) e descreva-os. O que não existir no FO2 e for criado mesmo assim
(ex.: `Spear_Run`) deve ser marcado como adaptação moderna no `.animlib.json` (`note`).

## 6. Godot

`prototypes/npc_pipeline/npc_actor.gd` (`NpcActor`): carrega o GLB, registra as bibliotecas num `AnimationPlayer`,
monta um `AnimationTree` (máquina de estados) em código, cria `BoneAttachment3D` na mão (osso `Weapon`) e nas
costas (osso `Chest`) com as matrizes de `.animlib.json`, troca a arma de ponto de fixação nos eventos das
animações e aplica o root motion. API: `setup`, `give_weapon`, `equip`, `unequip`, `locomotion`, `attack`.

Validação (sempre sem tocar o desktop em uso):

```powershell
# sem imagem
godot --headless --path . res://prototypes/npc_pipeline/npc_demo.tscn -- --quit-after     # espera NPC_DEMO_OK
# com capturas: lançar pelo mesmo mecanismo de desktop isolado de tools/QuietGodot.cs, com --capture <pasta>
```

## 7. Regras

- Nunca salvar sobre `BaseHumanMale.blend`, nem sobre BA2/ESM. Scripts abrem a fonte e gravam em outra pasta.
- O plugin `FRNpc_*.esp` fica em `Data\` do Fallout 4 **desativado** (não entra em `plugins.txt`).
- Um NPC só está "pronto" com: `.npc.json` sem avisos, prancha aprovada e `NPC_DEMO_OK`.
- Não gerar NPCs em lote antes de fechar as pendências do relatório.

## No jogo: protótipo do Templo (13/11/2026)

O jogador usa o modelo do **Narg** (`PlayerModel`) e o NPC do PID 0x01000112 usa o do **Cameron**
(`src/Preview/CreatureModels.cs`). Para trocar os modelos do jogo:

```powershell
blender --background <Npc>.blend --python D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\export_game_glb.py -- `
  --anim-blend D:\FalloutRemakeAssets\Characters\_AnimationLibraries\HumanAnimations_spear.blend `
  --clips D:\FalloutRemakeAssets\Characters\_AnimationLibraries\game_clips.json --out <Npc>_game.glb --max-texture 2048
```

- `game_clips.json` mapeia os nomes que o jogo toca (`Idle`, `Walk_Unarmed`, `RunForward`, `Combat_Unarmed_Idle`,
  `Attack_Unarmed_1`, `Death1`, `Dialogue_Idle`, `Combat_Spear_Idle`, `Walk_Spear`, `Attack_Spear_1`…) para as
  ações das bibliotecas compartilhadas. O root motion do FO4 sai, exceto em `Death1`, porque o jogo move o nó pela grade.
- A lança `Spear_hand` vai embutida no osso `Weapon`, na pegada da autoria. `AttachActor` a detecta, a deixa oculta
  e o jogo só a mostra quando o jogador empunha a lança (no lugar da lança genérica presa a `Arm_Hand.R`).
- Copie o resultado para `Assets/Characters/Cameron.glb` / `Narg.glb`. A pasta `Assets/` fica **fora do Git**, então
  copie também em cada checkout.
- Validado: `tools/Validate-Temple.ps1`, 26/26 etapas, com `CREATURE_MODEL_READY` dos dois, `TEMPLE_DUEL_OK` e
  `TEMPLE_KEY_OK`. Capturas em desktop isolado em `work/game_npcs/`.

### Lança nas duas mãos, sacar e guardar (13/11/2026)

- **Mão esquerda:** `mirror_actions.py` espelha os clipes de lança (`Spear_*_L`) refletindo a pose no plano sagital,
  com correção do repouso entre os lados, e grava `HumanAnimations_spear_lr.blend`. `export_game_glb.py` exporta os
  clipes `_L` e quatro lanças embutidas: `Spear_hand` (osso `Weapon`), `Spear_hand_L` (`WeaponLeft`) e `Spear_back` /
  `Spear_back_L` (`Chest`). As do lado esquerdo têm a malha espelhada, sem escala negativa.
- **No jogo** (`CreatureModels.cs`): o espaço de mão ativo (`ActiveHand`) escolhe os clipes. Mão esquerda usa
  `Combat_Spear_Idle_L`, `Walk_Spear_L` e `Attack_Spear_*_L`; mão direita usa os da autoria. Ao passar de desarmado
  para armado toca `Equip_Spear(_L)`, e a lança vai das costas para a mão no `AttachHand`. Ao passar de armado para
  desarmado (por exemplo, X para a mão vazia) toca `Unequip_Spear(_L)`, e a lança volta para as costas no
  `AttachBack` e some no fim. Os instantes vêm de `<modelo>.clips.json`, gerado junto do GLB e copiado para
  `Assets/Characters/`. Fora de combate, quem empunha a lança fica na postura de lança.
- **Verificação:** `CheckSpearHands` (`SpearHandPreviewChecks.cs`, na bateria `--preview-test`) gera
  `SPEAR_HANDS_OK`. `Validate-Temple`: 26/26.

## Base feminina e Chitsa (14/11/2026)

`BaseHumanFemale` é a base das mulheres, montada como a masculina: mesmo esqueleto de 144 ossos, mesmas 45 ações e
mesma assinatura (`rest_sha1 36bf9b90…`). As bibliotecas e as animações de lança valem para ela sem reautoria.

```powershell
python D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\build_female_base.py extract       # BA2 -> extracted\ (83 arquivos)
blender --background --python D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\build_female_base.py -- build
```

- **O que é do sexo:**
  - Malhas: `FemaleBody`, `FemaleHands`, `BaseFemaleHead`, `FemaleheadRear`, `FemaleEyes`, `FemaleMouth` e
    `FemaleEyeBrows`. As malhas de desmembramento `Cutpoint` do `FemaleBody.nif` são descartadas.
  - Texturas e materiais de `BaseHumanFemale`.
  - Parado, andar, correr, trotar, girar e diálogo vêm de `MT\Neutral\Female`, com os nomes de ação do masculino.
  - Golpes, soco, impactos e mortes o FO4 não separa por sexo.
- **Como monta:** reaproveita `BaseHumanMale/tools/build_humanoid_base.py` (cópia em memória, o arquivo não muda).
  O `.blend` leva `HumanArmature["fr_base_sex"] = "female"`.
- **Ajustes no pipeline para mulheres:**
  - `make_npc_plugin.py` mantém o sexo do template. Antes ele zerava o bit e tornava masculino um preset feminino.
    `skin_tone_preset` recusa NPC feminino, porque só conhece a camada masculina.
  - `build_npc.py`:
    - Aceita as duas bases.
    - Importa o FaceGen com nada ativo. Antes, o PyNifly anexava ao esqueleto os ossos `Hair_*_Cloth*` dos cabelos
      longos.
    - Leva o peso de ossos ausentes ao ancestral conhecido: as mechas seguem a cabeça, rígidas.
    - Registra o FaceGen na base pelos vértices da costura do pescoço. O FaceGeom feminino do CK vem ~2,1 unidades
      abaixo; o masculino vem alinhado.
    - Fecha o resíduo de escultura ali com transição de 3 unidades.
  - `body_weight.py` lê as tabelas `HumanRaceBoneScalesFemale*`. `export_game_glb.py` aceita `from_base` no JSON de
    clipes.
- **Chitsa:** `PresetFemale4` sem alterações. Cabelo `HairFemale08` em `HairColor13JetBlack`, com o mesmo RGB do
  Narg. Tom: o rosto do preset é mais claro e frio que a textura do corpo feminino. O corpo leva a luminância
  inteira (`body_tint_strength 1,0`) e metade da matiz (`body_tint_hue 0,5`; a matiz inteira deixava o corpo
  acinzentado). A outra metade some no pescoço (`neck_blend_radius 8`: cópia da textura do rosto com a cor do
  vizinho medida na costura, sumindo em 8 unidades). Roupa `ArroyoF_Wildman`
  (`wildmanoutfit_f` do Nuka-World, ajustada ao `BaseFemaleBody:0`, esconde 1145 faces do corpo).
  - Arquivos: `chitsa.npc_spec.json` e `chitsa.build.json`.
  - GLB do jogo: `export_game_glb.py --anim-blend HumanAnimations_spear_lr.blend --clips game_clips_female.json`,
    com 21 clipes e 4 lanças, iguais aos do Narg. Parado, andar, correr e diálogo são femininos.
- **Verificado:**
  - `Chitsa.npc.json` sem avisos.
  - Costura do pescoço com vão 0 (24 vértices; antes 0,2–0,6 após a translação, e 2,1 sem ela).
  - Penetração da lança no corpo e na roupa 0 nos 6 clipes armados, como no Narg.
  - `NPC_DEMO_OK` headless (49 expressões, boca controlável) e capturas no desktop isolado
    (`Chitsa\fo4_npc\renders\godot_demo`).
- **Limites:**
  - A caminhada feminina do FO4 rende ~11% menos (82 contra 92 un/s) e o jogo usa ritmo fixo, então pode haver um
    leve deslize dos pés.
  - As animações de lança têm o corpo do FO4 masculino.
  - As peças `Arroyo_*` foram ajustadas ao corpo masculino; mulheres usam peças `ArroyoF_*`. O build avisa se a
    malha alvo faltar.
  - A Chitsa não está no protótipo do Templo (nenhum PID a usa em `CreatureModels.cs`).

## Mingan (14/11/2026)

`PresetMale4` sem sliders, envelhecido só com opções prontas do criador de personagem do FO4:

- **Compleição:** `SkinHeadOldMale` (`00128C59`, uma das 5 compleições masculinas da `HumanRace`), no campo
  `head_texture` do spec. O `_d` assado pelo CK se aproxima da textura `OldHumanMaleHead` (correlação de detalhe 0,695
  contra 0,625 da jovem); o controle (Cameron, compleição padrão) dá o inverso (0,641 contra 0,668).
- **Pele do corpo:** `SkinOldNaked` (`00128C5C`): o mesmo `MaleBody.nif` com as texturas `OldHumanMale`, aplicadas
  no corpo e nas mãos pela opção nova `skin_textures` do `build_npc.py`.
- **Careca e sem barba:** `Beard15` removida; o cabelo foi trocado por `BoyHairNone` (`001F9AD7`), a peça de cabelo
  vazia do jogo. Sem peça de cabelo, o CK põe o padrão da raça (`HairMale01`). Não existe peça "careca" para homem
  adulto. As sobrancelhas desse preset são camada de tinta assada no rosto, não peça.
- **Tom:** como a Chitsa. Careca, a borda entre o rosto e a nuca (`HeadRear`, que usa a pele do corpo) fica à mostra
  no couro cabeludo, e a transição a esconde.
- **Roupa:** a do Narg, padrão de todo personagem masculino jogável. A padrão feminina é a da Chitsa.
- **GLB do jogo:** `game_clips.json` e `HumanAnimations_spear_lr.blend`, com 21 clipes.
- **Verificado:** `Mingan.npc.json` sem avisos, costura do pescoço com vão 0, `NPC_DEMO_OK` (91 expressões) e
  capturas no desktop isolado (`Mingan\fo4_npc\renders\godot_demo`).

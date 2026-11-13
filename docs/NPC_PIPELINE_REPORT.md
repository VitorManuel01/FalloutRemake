# Relatório técnico — pipeline de NPCs 3D, equipamentos e animações (prova de conceito: Cameron)

Data: 2026-11-12 · Ambiente: Blender 5.2.2 LTS, PyNifly 29.1.0, Creation Kit (Fallout 4, Steam), Godot 4.7.2 mono.
Guia de uso: [NPC_PIPELINE.md](NPC_PIPELINE.md).

Classificação usada: **Implementado e verificado** (código + teste executado nesta sessão) ·
**Parcial** (funciona, com ressalva concreta) · **Proposta** (não implementado).

> Nada disto é gameplay integrado. É uma cena isolada (`prototypes/npc_pipeline/`) e ferramentas externas.
> O Cameron do jogo (`TemplePreview`, COM-004) continua usando o modelo anterior; nenhum sistema do remake foi alterado.

## 1. Auditoria do que já existia (Fase A)

| Item | Estado verificado |
|---|---|
| `BaseHumanMale.blend/.glb` (Fallout 4) | Íntegro: 144 ossos, 7 malhas, 45 ações com marcadores Havok, ossos `Weapon`, `WeaponLeft`, `AnimObject*`. Auditado em modo headless. |
| Importador HKX com root motion (`BaseHumanMale/tools/build_humanoid_base.py`) | Reaproveitado sem modificação para 11 clipes novos. |
| Cameron anterior (Tripo SmartMesh + esqueleto FO4, 9–11/11) | Preservado intacto em `Characters/Cameron/` (estratégia antiga; não usado aqui). |
| Páginas de memória `base-human-male-fo4` e `cameron-e-narg-rigged-tripo3d` | **Desatualizadas** (citam 13 animações/143 ossos; o real são 45/144). |
| Creation Kit | Instalado; `-ExportFaceGenData` existe no executável e **funciona** (ver §2). |
| xEdit/FO4Edit, BodySlide, Pillow | Não instalados. Contornado com leitor/escritor próprio de plugin. |
| Sistema de personagens do remake | `src/Preview/CreatureModels.cs` (`ActorRig`, `PlayClip`, `SpearHand` no osso `Arm_Hand.R` de outro esqueleto). Não tocado. |

## 2. Cameron: aparência, corpo e esqueleto (Fase B) — Implementado, com ressalvas artísticas

Fluxo executado: `make_npc_plugin.py` → `FRNpc_Cameron.esp` (registro `FR_Cameron`, FormID `00000800`) →
Creation Kit por linha de comando em desktop isolado (**78 s**) → `00000800.NIF` + `_d/_msn/_s.tga` →
`build_npc.py` → `Cameron.blend`, `Cameron.glb` (31,6 MB, sem animações), `Cameron.npc.json` (0 avisos).

- Rosto: geometria esculpida pelo CK (desvio médio de 0,22 unidade em relação ao rosto-base, mesma topologia de
  1.696 vértices), 91 shape keys de expressão transferidas do rosto-base, cabelo `HairMale15` preto, sem barba.
- Corpo e mãos: malhas originais do FO4; esqueleto idêntico ao das bibliotecas (`rest_sha1 36bf9b90…`).
- Referência do FO2: arte `NMWARR`, "young man with bulging muscles" (`actemvil.msg` 102); ver
  `Characters/Cameron/reference_fo2/REFERENCIAS_FO2_CAMERON.md`.

Ressalvas (não são placeholders escondidos, são limites reais):
1. **O rosto parte do registro de um NPC do jogo** (`BoSPaladinDanse`: musculoso, cabelo preto) com tom de pele
   `HumanSkinBase08`, sem barba. Não houve escultura facial dirigida — o sprite de 65 px e a ausência de talking
   head não dão referência de rosto. Um artista pode refinar no CK; o fluxo aceita (`-SkipCreationKit`).
2. Cabelo: o sprite sugere topo reto; `HairMale15` é mais cheio. Trocar é uma linha no spec
   (`replace_head_parts`), mas escolher entre os 45 cortes exige conferência visual.
3. **Tom de pele do corpo:** o ajuste automático (`body_tint: auto`) deu `[1,1,1]`; há diferença visível de tom e
   de sujeira entre rosto e pescoço. Precisa de método melhor (amostrar a faixa do pescoço no UV) ou valor manual.
4. Cílios descartados (o NIF traz textura obsoleta; a real vem do BGSM). Malhas de efeito do olho/boca descartadas
   por não terem equivalente PBR (mesma decisão do humanoide-base).
5. Variação corporal (`MWGT` magro/musculoso/gordo) **não é aplicada**: o FaceGen não assa o corpo.
6. Só corpo masculino. O feminino exige repetir a construção do humanoide-base.

## 3. Animações básicas (Fase C) — Implementado e verificado

Biblioteca `Unarmed` (8 clipes do FO4): Idle, Walk, Run, CombatIdle, Attack_Punch, Hit, Death, Dialogue.
Verificado no Godot: `NPC_DEMO_LIBRARY Unarmed clips=8 missing_bones=0`, transições por `AnimationTree`, root motion
(1,9 m em 1,6 s de caminhada). A equivalência Blender↔Godot das 45 animações de origem já estava medida no
relatório do humanoide-base (erro ≤ 0,00017 unidade) e não foi refeita.

**Expressões faciais e fala (verificado separadamente):** as 91 shape keys chegam ao Godot como blend shapes e
`JawOpen` é controlável (`NPC_DEMO_FACE`). **Não há** lip-sync nem animação facial: o FO4 usa `.lip`/FaceFX, não
portado. Olhos não têm osso de mira. Classificação: *Parcial* (dados disponíveis, sistema inexistente).

## 4. Animações de lança fiéis ao Fallout 2 (Fase D) — Implementado e verificado (v2); fidelidade por interpretação

O que os dados do FO2 dizem (fatos): o grupo G de `NMWARR` tem idle, andar, sacar, guardar, esquiva, estocada e
arremesso; **não existe corrida com lança**; o Cameron original está **desarmado**.
O `2HM` do Fallout 4 não serve direto: o saque sai do quadril para uma guarda de duas mãos (conferido em prancha).

### 4.1 Por que a v1 estava quebrada (diagnóstico medido)

A v1 passou nos testes de estado/evento, mas estava visualmente errada — os testes não mediam o braço nem a pegada.
Medindo contra as próprias animações do Fallout 4 (1.134 amostras de 1HM/2HM/H2H/MT, `probe_arm.py`):

| | Dobra do punho | Torção total do antebraço | Torção só na mão |
|---|---|---|---|
| FO4 original (p1–p99) | até 50° | −38° a 69° | −11° a 26° |
| v1 `Spear_Idle` | 110–128° | 15–27° | até 22° |
| v1 `Spear_Equip` / `Thrust` | até 147–150° | ±160–178° | ±160–168° (antebraço parado: "papel de bala") |

Causas: (1) IK genérico do Blender sem o eixo real do cotovelo nem torção nos ossos `ForeArm2/3`; (2) giro da mão
em volta da haste escolhido por uma dica fixa; (3) a lança encaixada pelo centro da caixa do modelo — a fita
pendurada desloca a caixa e a haste passava ~4,7 cm ao lado do punho; (4) alvos fora do alcance do braço.

### 4.2 Método da v2 (`author_spear_animations.py` + `arm_rig.py` + `weapon_fit.py`)

- IK analítico de dois segmentos; eixo do cotovelo medido nos clipes do FO4 (`[0, 0,05, 1,0]` no braço) e torção
  distribuída como no FO4 (acumulada 4 % / 35 % / 66 % em `ForeArm1/2/3`).
- O giro da mão em volta da haste é livre e escolhido por **programação dinâmica sobre o clipe inteiro**
  (dobra e torção do punho + suavidade), com referência de giro por transporte paralelo ao longo da haste.
- Pegada (dedos + osso `Weapon`) do `2HM_Idle`; eixo da haste medido em `BaseballBat.nif` (+Y do osso `Weapon`).
- Lança encaixada pela linha central da **haste** (mediana das fatias finas), em Blender e no Godot.
- Lança 160 un (≈1,2× a altura, como no GA), mão a 78 un do cabo (cintura com o cabo no chão).
- Mão para 3 quadros ao agarrar/soltar a lança nas costas: a troca de fixação acontece parada.

### 4.3 Resultado (v3; métricas em `HumanAnimations_spear.metrics.json`)

Limites = percentil 99 de uma **linha de base fixa e explícita** (lista gravada no `.metrics.json`): os 45 clipes do
humanoide-base + os 11 de manuseio de arma do FO4 (sacar, guardar, ataques e idle 2HM), **sem** mortes, reações a
golpe e cambaleios (movimento involuntário dobra a mão além do natural). Punho ≤ 45,4° (p99 43,4° + 2°), torção do
antebraço −47,5° a 78,3°. Clipes importados só para estudo não entram — na v2 a linha de base dependia do que estava
no arquivo, e importar ataques chegou a afrouxar o limite de 50° para 60° sem decisão de ninguém.

| Clipe | Ref. FO2 | Base FO4 | Punho máx | Atravessa o corpo | Outras verificações |
|---|---|---|---|---|---|
| `Spear_Idle` | GA quadro 0 | `MT/Neutral/PoseA_Idle1` | 15,8° | 0 | cabo no chão (Godot: 0,0 cm), ponta a 2,25 m, inclinação 9,3° |
| `Spear_Idle_Fidget` | GA quadros 2–10 | idle + IK do braço esquerdo | 14,4° (esq. 42,3°) | 0 | mão aberta na testa protegendo os olhos; tocado de tempos em tempos |
| `Spear_Walk` | GB | `MT/Neutral/WalkForward` | 35,9° | 0 | lança horizontal no quadril, ponta à frente |
| `Spear_Run` | **não existe no FO2** | `MT/Neutral/RunForward` | 35,9° | 0 | adaptação moderna, marcada no `.animlib.json` |
| `Spear_Equip` | GC (1,25 s) | idle + IK | 45,3° | 0 | troca costas→mão: 0,1 mm (Godot) |
| `Spear_Unequip` | GD (1,1 s) | idle + IK | 45,3° | 0 | troca mão→costas: 0,1 mm (Godot) |
| `Spear_Attack_Thrust` | GF (1,0 s, impacto 0,3 s) | corpo inteiro por IK sobre o idle | 60,1° (limite de golpe do FO4: 64°) | 0 | perna direita sobe e avança; lança desliza pela mão; sem giro brusco |

**Estocada v4 (refeita após revisão do usuário).** A v3 avançava a perna errada (a base era um soco cruzado do FO4,
que leva a perna esquerda à frente), distorcia a cintura (tronco "destorcido" sobre uma bacia torcida) e girava o
braço esquerdo ~172° num quadro (o plano do cotovelo virava quando o braço passava pela linha do polo). Na v4:

- **Corpo inteiro por IK** sobre a "vida" do idle (`build_body_action`), sem golpe do FO4. Ela controla:
  - o centro de massa (posição, giro e inclinação);
  - a torção e a inclinação do tronco distribuídas na coluna;
  - as clavículas, com protração do ombro direito no impacto;
  - a cabeça estabilizada;
  - as pernas por IK (eixo do joelho medido no FO4), com o calcanhar de trás erguido.
- **Sequência lida no FRM GF de perfil e na ampliação:**
  - F1: a perna **direita** começa a subir e a lança desce em diagonal;
  - F2: joelho alto, tronco um pouco para trás, braço recolhido (tração);
  - F3–F4: o pé direito pousa bem à frente em afundo, a perna esquerda estica atrás, quadril e ombro direito giram
    para a frente, o braço direito estende e a lança **desliza pela mão** até ela ficar perto do cabo (alcance
    máximo; no F3 quase não sobra lança atrás da mão), com o braço esquerdo atrás;
  - F5–F9: volta.
- **Pose da mão nas fases intermediárias:** recuo, empurrão e volta são escolhidos pelo otimizador numa vizinhança
  da intenção artística (`refine_keys`, busca de ±6–8 un), em vez de chutados.
- **Limite físico encontrado:** com a mão do FO4 não existe pegada que envolva a haste **e** deixe braço e lança em
  linha horizontal na altura do ombro, como no pixel art.
  - Testes de inclinação da haste no punho (`probe_grip_tilt.py`, `probe_grip_wrap.py`): os dedos só envolvem a
    haste até ~10–15°.
  - Busca de direção do braço (`probe_reach.py`): com a pegada original, braço reto à frente pede 48–66° de punho.
  - A estocada usa a pegada original do FO4 (punho fechado em volta da haste, conferido em close). O braço desce
    estendido para a frente até a altura do quadril do afundo, onde a lança está no F3.
- **Limite de golpe:** o punho é julgado pelos **golpes 1HM/2HM do próprio FO4** (p99 62° em todos os quadros; um 2HM
  chega a 102° no impacto). A v4 fica em ≤ 60°.
- **Novas verificações anatômicas** (todos os clipes):
  - velocidade de giro de cada osso ≤ 1,1× o giro mais rápido do FO4 (pega o "360° no ombro");
  - ângulos de joelho e quadril e torção bacia–tórax dentro do mínimo e do máximo do FO4 (±5°);
  - pé apoiado sem deslizar.
- **Limitações que continuam:**
  - O braço da estocada fica mais baixo que no sprite (quadril × peito).
  - A pegada diagonal de verdade, que deixaria o braço na altura do ombro, exige reposicionar a mão: afastar os
    dedos, levar o polegar à oposição e apoiar a haste no calcanhar da mão. Isso é trabalho de animador e está
    registrado como proposta.

**Braço esquerdo v5 (o ombro ainda "dava a volta" na v4).** Medida de `probe_left_arm.py`: do quadro 9 ao 16, o
úmero esquerdo ficava girado −143° para dentro em relação à clavícula. A faixa do FO4 é de −78° a 41°, e o giro se
desfazia de uma vez entre os quadros 16 e 17. A verificação de velocidade não pegou isso porque o giro mais rápido do
FO4 nos golpes é alto. A causa: o alvo da mão ficava atrás das costas a 24 un do ombro, com o braço dobrado, o que é
uma chave de braço. Na v5:
- `arm_rig.ArmChain.hum_twist` mede a rotação interna e externa do úmero, e `calibrate` grava a faixa do FO4.
- Braço esquerdo: `plan_left` escolhe, por programação dinâmica, quanto girar o plano do cotovelo em volta da linha
  ombro–punho. O polo vira só intenção, e o giro mínimo deixa o úmero dentro da faixa, sem saltos. No braço direito,
  `frame_cost` também penaliza o úmero fora da faixa.
- Poses do braço esquerdo refeitas pelo FRM GF, no espaço do **peito** (acompanha a torção do tronco):
  - F1: sai para o lado;
  - F2: fica à frente na altura do peito;
  - quadro 9: arco lateral;
  - F3–F4: atrás, para fora e quase estendido (cotovelo ~35°); com o tronco inclinado à frente, sobe atrás como no
    sprite;
  - F5: volta.
- Nova verificação em todos os clipes: rotação do úmero dos dois braços dentro do mínimo e do máximo do FO4 (±5°).
  Resultado da estocada: esquerdo de −66° a 18°, direito de −44° a 43°.
- Ressalva: a faixa do úmero **direito** no FO4 chega a 175°. Esse valor vem do saque 2HM por cima do ombro, onde a
  decomposição do giro é ambígua com o braço elevado, então essa verificação só é útil no lado esquerdo e nas poses
  baixas. O saque e a guarda (até 154°) ficam dentro dela, mas não foram julgados por esse critério.

**Lança sem fitas.** As fitas do modelo do Sketchfab foram feitas para a lança deitada e "flutuavam" com ela em pé.
`strip_weapon_parts.py` gera uma **cópia derivada** sem as 18 partes soltas penduradas; o original não foi alterado
(hash conferido). Arquivo: `DownloadedExternal/Sketchfab/Weapons/derived/fallout_spear_handpainted_sem_fitas.glb`.

**Ponta no saque (GC quadros 3–4), resolvida.** Seguindo a rotação contínua da lança do F3 ao F9 na vista de perfil
(E), onde a ponta é visível nos quadros 7–9, a ponta está para **baixo** no F3–F4. É o que a animação faz.

Pegada verificada no Godot com o modelo real, nos passos 3–6 da demonstração: a haste passa pelo ponto de
empunhadura do FO4 (0,0 mm) e a 3,2 cm do centro dos dedos médios (dentro do punho fechado). Os closes da mão e do
gesto estão em `work/npc_pipeline_captures/cameron_v3/`. As comparações de perfil com os sprites estão em
`_AnimationLibraries/renders/v3/compare_GF_side.png` e `compare_GA_side.png`.

Limitações que continuam:
- Os dedos da mão esquerda no gesto mantêm a curvatura de repouso do FO4 (mão relaxada, não totalmente esticada).
- No gesto, a lança fica na pose do idle; o sprite parece incliná-la mais, mas a perspectiva do pixel art é ambígua.
- A lança nas costas é **adaptação**: no FO2 ela surge atrás do ombro.
- Não feitos: `Spear_Dodge` (GE), `Spear_Throw` (GM), variações por direção, ataques de outras armas.
- A fidelidade foi conferida por descrição e por pranchas lado a lado, **não** por sobreposição quadro a quadro.
### 4.4 GLB para visualização

`Characters/Cameron/fo4_npc/Cameron_preview_animado.glb` (37,7 MB): Cameron + as 15 animações + lança presa aos
ossos `Weapon`/`Chest`, que troca de lugar sozinha (visibilidade por escala, interpolação em degrau). Abre em
qualquer visualizador glTF. Versão leve `Cameron_preview_animado_leve.glb` (texturas ≤ 1024 px, 23,0 MB,
`--max-texture 1024`) para enviar a outros dispositivos. Ambas validadas no Godot (`PREVIEW_OK`: 15 animações, trocas nos quadros certos, cabo no chão).
No jogo **não** se usa esse arquivo: o Godot combina o GLB sem animações com as bibliotecas compartilhadas.
Gerado por `export_preview_glb.py` (detalhe: o repouso das lanças é 0,001 porque o importador do Godot descarta
trilhas iguais ao repouso e a escala 1 constante sumia).
## 5. Roupas e equipamentos modulares (Fase E) — Parcial

- `fit_garment.py` implementado e executado: 884 vértices, **0 sem peso**, clipping em repouso 0 % e no máximo
  1,7 % dos vértices da peça durante caminhada, corrida e estocada; 628 faces do corpo ocultadas na montagem.
- **A peça testada é sintética** (`TribalTrousers_Proto`: casca gerada a partir do corpo, sem pesos, para simular a
  chegada de uma malha sem rig). **Nenhuma roupa real do Tripo3D passou pelo fluxo**: o alinhamento automático
  (`--fit-bbox`) e a importação GLB/OBJ/FBX estão escritos mas **não foram exercitados** com um asset real.
- Faltam no visual do Cameron: tira diagonal do ombro, faixas nos bíceps, proteção das canelas.
- A lança usada é `DownloadedExternal/Sketchfab/Weapons/fallout_spear_handpainted.glb`: lâmina serrilhada e fita
  pendurada, como o ícone de inventário do FO2 (`spear.png`), não como o sprite de combate (ponta pequena). O
  encaixe agora usa a linha central da haste e detecta a ponta sozinho (`"tip_end": "auto"`).
- Troca de roupa em tempo de execução no Godot: *Proposta* (hoje a roupa é assada no GLB do NPC).

## 6. Bibliotecas compartilhadas (Fase F) — Implementado e verificado

`Human_Unarmed` (8) e `Human_Spear` (6) como `AnimationLibrary` `.res`; `NpcActor` monta `AnimationPlayer` +
`AnimationTree` em código. Dois modelos diferentes (um NPC de teste com outro rosto/cabelo e o Cameron) rodaram a
mesma sequência com as mesmas bibliotecas, sem nenhum clipe duplicado. Requisito real de compatibilidade:
mesmos nomes de osso e mesma pose de repouso (assinatura SHA-1). Esqueletos diferentes (criaturas, corpo
feminino, modelos do Tripo com rig próprio) **não** são intercambiáveis sem retarget.

## 7. Automação (Fase G)

`New-FalloutNpc.ps1` encadeia plugin → Creation Kit → Blender → prancha → Godot. Teste de ponta a ponta aprovado (§9). Totalmente automático: leitura de plugin/BA2, registro do NPC, FaceGen, montagem, materiais,
bibliotecas, validação. Dependem de pessoa: desenho do rosto, escolha de cabelo, geração das roupas, aprovação das
pranchas, retoque de pesos e de animação.

Problemas encontrados e resolvidos (úteis a quem continuar):
- `shape_key_add` cria a chave com valor 1,0 no Blender 5.2 → rosto "derretido" (só visto na prancha).
- O `Fallout4.esm` atual repete grupos de topo (`NPC_`, `WEAP`…): o primeiro leitor achava 314 de 3.015 NPCs.
- O lançador isolado põe aspas em cada argumento e o CK ignora `"-ExportFaceGenData:…"` (abre o editor e fica
  parado); resolvido com um `powershell.exe` intermediário. Diagnóstico: `Inspect-IsolatedDesktop.ps1`.
- O CK grava as texturas FaceCustomization em `.tga`, embora o NIF aponte para `.dds`.
- Os ossos do braço do FO4 não têm o eixo Y ao longo do antebraço: dobra/torção do punho precisam do eixo real.
- A "menor rotação" até a direção da haste muda de referência quando a haste vira; usada como zero do giro da mão,
  criava saltos de 180° falsos. Resolvido com transporte paralelo.
- O mapa nome→ação ao anexar ações de outro .blend precisa usar a mesma ordem da lista pedida (a 1ª versão do GLB
  de visualização saiu com clipes trocados; detectado pelo número de quadros).

## 8. Alterações feitas fora deste repositório

- `D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\` (pasta nova, 18 arquivos; nada existente foi editado; não commitada).
- `D:\FalloutRemakeAssets\Characters\`: pastas novas `Cameron\fo4_npc`, `Cameron\reference_fo2`,
  `_AnimationLibraries`, `_Garments`, `_PipelineTests`. Nenhum arquivo anterior foi sobrescrito.
- Instalação do Fallout 4: adicionados `Data\FRNpc_Cameron.esp` (desativado) e as pastas FaceGen desse plugin;
  `EditorWarnings.txt` e `CreationKitPrefs.ini` foram regravados pelo próprio CK. Nenhum arquivo do Fallout 2 tocado.
- Neste worktree: `prototypes/npc_pipeline/`, `docs/NPC_PIPELINE*.md` (branch `agent/claude-work`) e
  `Assets/Characters/NpcPipeline/` (ignorado pelo Git).

## 9. Testes executados

| Teste | Resultado |
|---|---|
| `author_spear_animations.py` (v4) | `SPEAR_METRICS_OK`: 7 clipes dentro dos limites da linha de base fixa, sem atravessar o corpo, sem salto, sem giro brusco, pernas/quadril/cintura e pé apoiado dentro do FO4 |
| `npc_demo.tscn` headless com o Cameron | `NPC_DEMO_OK`, 40 verificações (inclui pegada, salto na troca, encaixe da haste e o gesto do idle) |
| `npc_demo.tscn` com janela em desktop isolado | `NPC_DEMO_OK`, 15 capturas (passos, closes da mão e do gesto) em `work/npc_pipeline_captures/cameron_v4/`, desktop de entrada intacto |
| GLB de visualização no Godot | `PREVIEW_OK` (14 animações, lança troca nos quadros certos, cabo no chão) |
| Mesmo teste com outro NPC (rosto de `PrestonGarvey` do BA2) | `NPC_DEMO_OK` |
| `build_animation_libraries.gd` | `ANIMLIB_BUILD_OK` (144 ossos, 8 + 6 clipes) |
| `New-FalloutNpc.ps1` ponta a ponta | 6 etapas OK numa única execução (plugin 0 s, Creation Kit 56 s, Blender 16 s, prancha 7 s, cópia, Godot `NPC_DEMO_OK`) |
| `TempleInspector --self-test` | **não executado**: nenhum arquivo de `src/` foi alterado |

## 10. Próximos passos sugeridos

1. Passar uma roupa real do Tripo3D pelo `fit_garment.py` (calça, tira do ombro) e calibrar `--fit-bbox`.
2. Corrigir o tom do corpo e escolher o cabelo; refinar o rosto no CK se desejado.
3. Esticar os dedos no gesto do idle (pose de mão aberta) e, se quiser mais fidelidade, sobrepor quadro a quadro.
4. Decidir a lança (ícone do inventário × sprite de combate); depois `Spear_Throw`/`Spear_Dodge` e a próxima classe de
   arma (faca: grupo D), reaproveitando `arm_rig.py`.
5. Portar `NpcActor` para C# e ligá-lo a `CreatureModels` só depois dos itens 1–3.
6. Atualizar as páginas de memória desatualizadas citadas em §1.

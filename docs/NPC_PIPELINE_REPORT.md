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

## 4. Animações de lança fiéis ao Fallout 2 (Fase D) — Implementado; fidelidade parcial

O que os dados do FO2 dizem (fatos): o grupo G de `NMWARR` tem idle, andar, sacar, guardar, esquiva, estocada e
arremesso; **não existe corrida com lança**; o Cameron original está **desarmado**.
O `2HM` do Fallout 4 não serve direto: o saque sai do quadril para uma guarda de duas mãos (conferido em prancha).

Método: corpo de clipes do FO4 + braço direito por IK "assado", seguindo a trajetória descrita dos FRMs; pegada
(dedos e osso `Weapon`) copiada do `2HM_Idle`; eixo da arma medido num NIF real (`BaseballBat.nif`: +Y do osso).

| Clipe | Ref. FO2 | Base FO4 | Verificação |
|---|---|---|---|
| `Spear_Idle` | GA | `MT/Neutral/PoseA_Idle1` | Godot: cabo a 5,5 cm do chão, ponta a 2,07 m, inclinação 8,2° |
| `Spear_Walk` | GB | `MT/Neutral/WalkForward` | lança quase horizontal, ponta para a frente, desloca > 0,8 m |
| `Spear_Equip` | GC (1,25 s) | idle + IK | evento `AttachHand` troca costas→mão; prancha conferida |
| `Spear_Unequip` | GD (1,1 s) | idle + IK | evento `AttachBack` troca mão→costas |
| `Spear_Attack_Thrust` | GF (1,0 s, impacto 0,3 s) | `1HM/AttackStandingPower` reamostrado | evento `HitFrame`; afundo baixo como no frame 3 |
| `Spear_Run` | **não existe no FO2** | `MT/Neutral/RunForward` | adaptação moderna, marcada no `.animlib.json` |

Limitações:
- **Erro residual de IK de até 7,9 unidades (~11 cm)** em alguns frames: alvos no limite do alcance do braço
  (36,5 unidades do ombro ao pulso). Visível como o cabo 5,5 cm abaixo do chão no idle.
- O gesto do idle (mão esquerda à testa, frames 2–10 do GA) não foi reproduzido.
- A lança guardada nas costas é **adaptação**: no FO2 ela simplesmente surge atrás do ombro no frame 3.
- O giro do pulso não é distribuído pelos ossos de torção do antebraço (possível "papel de bala" no punho).
- A estocada inclina o tronco mais que o sprite; pede retoque artístico.
- Não feitos: `Spear_Dodge` (GE), `Spear_Throw` (GM), variações por direção, ataques de outras armas.
- Fidelidade conferida por descrição e pranchas lado a lado, **não** por sobreposição quadro a quadro.

## 5. Roupas e equipamentos modulares (Fase E) — Parcial

- `fit_garment.py` implementado e executado: 884 vértices, **0 sem peso**, clipping em repouso 0 % e no máximo
  1,7 % dos vértices da peça durante caminhada, corrida e estocada; 628 faces do corpo ocultadas na montagem.
- **A peça testada é sintética** (`TribalTrousers_Proto`: casca gerada a partir do corpo, sem pesos, para simular a
  chegada de uma malha sem rig). **Nenhuma roupa real do Tripo3D passou pelo fluxo**: o alinhamento automático
  (`--fit-bbox`) e a importação GLB/OBJ/FBX estão escritos mas **não foram exercitados** com um asset real.
- Faltam no visual do Cameron: tira diagonal do ombro, faixas nos bíceps, proteção das canelas.
- A lança usada é `DownloadedExternal/Sketchfab/Weapons/fallout_spear_handpainted.glb` (estilizada; não parece a
  do FO2). A heurística de ponta errou nesse modelo; corrigido com `"tip_end": "low"` na configuração.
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
- IK com meta de rotação junto sacrificava o alcance (erro de 22–31 unidades) → IK só de posição + cópia de rotação.

## 8. Alterações feitas fora deste repositório

- `D:\Dev\FalloutAssetPipeline\tools\npc_pipeline\` (pasta nova, 11 arquivos; nada existente foi editado).
- `D:\FalloutRemakeAssets\Characters\`: pastas novas `Cameron\fo4_npc`, `Cameron\reference_fo2`,
  `_AnimationLibraries`, `_Garments`, `_PipelineTests`. Nenhum arquivo anterior foi sobrescrito.
- Instalação do Fallout 4: adicionados `Data\FRNpc_Cameron.esp` (desativado) e as pastas FaceGen desse plugin;
  `EditorWarnings.txt` e `CreationKitPrefs.ini` foram regravados pelo próprio CK. Nenhum arquivo do Fallout 2 tocado.
- Neste worktree: `prototypes/npc_pipeline/`, `docs/NPC_PIPELINE*.md` (branch `agent/claude-work`) e
  `Assets/Characters/NpcPipeline/` (ignorado pelo Git).

## 9. Testes executados

| Teste | Resultado |
|---|---|
| `npc_demo.tscn` headless com o Cameron | `NPC_DEMO_OK`, 26 verificações, 8 passos |
| `npc_demo.tscn` com janela em desktop isolado | `NPC_DEMO_OK`, 8 PNGs em `work/npc_pipeline_captures/cameron/`, desktop de entrada intacto |
| Mesmo teste com outro NPC (rosto de `PrestonGarvey` do BA2) | `NPC_DEMO_OK` |
| `build_animation_libraries.gd` | `ANIMLIB_BUILD_OK` (144 ossos, 8 + 6 clipes) |
| `New-FalloutNpc.ps1` ponta a ponta | 6 etapas OK numa única execução (plugin 0 s, Creation Kit 56 s, Blender 16 s, prancha 7 s, cópia, Godot `NPC_DEMO_OK`) |
| `TempleInspector --self-test` | **não executado**: nenhum arquivo de `src/` foi alterado |

## 10. Próximos passos sugeridos

1. Passar uma roupa real do Tripo3D pelo `fit_garment.py` (calça, tira do ombro) e calibrar `--fit-bbox`.
2. Corrigir o tom do corpo e escolher o cabelo; refinar o rosto no CK se desejado.
3. Reduzir o erro de IK (alvos dentro do alcance, torção do antebraço) e retocar a estocada.
4. Lança com a aparência do FO2; depois `Spear_Throw`/`Spear_Dodge` e a próxima classe de arma (faca: grupo D).
5. Portar `NpcActor` para C# e ligá-lo a `CreatureModels` só depois dos itens 1–3.
6. Atualizar as páginas de memória desatualizadas citadas em §1.

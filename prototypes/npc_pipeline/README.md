# prototypes/npc_pipeline — prova de conceito de NPCs humanos (Fallout 4 → Godot)

Cena isolada. **Não é gameplay integrado** e não altera nenhum sistema do remake.
Guia: [docs/NPC_PIPELINE.md](../../docs/NPC_PIPELINE.md) · Relatório: [docs/NPC_PIPELINE_REPORT.md](../../docs/NPC_PIPELINE_REPORT.md)

| Arquivo | Papel |
|---|---|
| `npc_actor.gd` | Ator reutilizável: GLB sem animações + `AnimationLibrary` compartilhadas + `AnimationTree` + pontos de fixação de arma |
| `build_animation_libraries.gd` | Converte `Human_<Lib>.glb` + `.animlib.json` em `Assets/Characters/NpcPipeline/libraries/human_<lib>.res` |
| `npc_demo.tscn` / `npc_demo.gd` | Sequência de 8 passos do Cameron com verificações numéricas (`NPC_DEMO_OK`) |
| `npc_demo_config.json` | Modelo, bibliotecas e arma usados pela demonstração |

Assets necessários em `Assets/Characters/NpcPipeline/` (fora do Git): `Cameron.glb`, `spear.glb`,
`libraries/human_unarmed.res`, `libraries/human_spear.res` e os `.animlib.json`. Para recriá-los:

```powershell
$godot = 'D:\Downloads\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe'
Copy-Item D:\FalloutRemakeAssets\Characters\Cameron\fo4_npc\Cameron.glb Assets\Characters\NpcPipeline\
Copy-Item D:\FalloutRemakeAssets\DownloadedExternal\Sketchfab\Weapons\fallout_spear_handpainted.glb Assets\Characters\NpcPipeline\spear.glb
& $godot --headless --path . --script res://prototypes/npc_pipeline/build_animation_libraries.gd -- --src D:/FalloutRemakeAssets/Characters/_AnimationLibraries/godot
& $godot --headless --path . res://prototypes/npc_pipeline/npc_demo.tscn -- --quit-after
```

Capturas: iniciar a mesma cena com `--capture <pasta>` pelo lançador de desktop isolado (`tools/QuietGodot.cs`),
nunca no desktop em uso.

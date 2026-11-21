# Catálogo de Assets — Fallout: Vault 13 (Final Development Build)

- **Fonte:** `D:\FalloutRemakeAssets\Mods\Fallotu Vault 13 - Final Development Build-85307-Final-1740008786.rar` (Nexus Mods #85307)
- **Extraído em:** `D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data\`
- **Inventário bruto:** `47.860` arquivos (`16,83 GB`), totalmente soltos (`Meshes/`, `Textures/`, `Materials/`, `Sound/`, `FalloutVault13.esm` — sem necessidade de desempacotar BA2).
  - `536` malhas `.nif` (ver índice completo em `D:\FalloutRemakeAssets\Mods\Vault13_nif_catalog.txt`)
  - `409` materiais `.bgsm` / `.bgem`
  - `475` animações `.hkx`
  - `21.271` texturas `.dds`
  - `7.658` áudios `.wav` + `5.786` `.lip`
- **Política de conversão:** Materiais/texturas são resolvidos primeiro em `Vault13_FinalBuild\v13final\Data\` com fallback estrito para `Fallout 4\Data\*.ba2` (nunca `Fallout New Vegas\Data`). Nenhum `.glb` pré-existente de `main` é sobrescrito; novos GLBs ficam em `Assets/Arroyo/Vault13/` e `Assets/Characters/Garments/`.

---

## Tier 1 — Importados Agora para Arroyo e o Escolhido (Prólogo)

### 1. Roupas e Armaduras Modulares do Escolhido (`Assets/Characters/Garments/`)
Rigged nos 144 ossos canônicos (`BaseHumanMale.blend` / `BaseHumanFemale.blend`) para troca dinâmica em runtime sobre o `Skeleton3D` de todos os 33 modelos jogáveis (Narg, Mingan, Chitsa e 30 presets), preservando cabeça, cabelo, barba, mãos, lança e todas as animações:

| GLB exportado | Origem NIF / Materiais | Uso no jogo |
|---|---|---|
| `Vault13Suit_Male.glb` | `FalloutVault13/Clothes/Vaultsuit/Vault13Suit/Vault13Suit.nif` (`VaultSuitCleanM.BGSM`, `VaultSuitCleanMtrim.BGSM`, `vaultsuitMnumber13.bgsm`) | Traje oficial do Refúgio 13 masculino — vestido automaticamente ao sair da caverna do Templo dos Testes em Arroyo Village (`Map 4/5/35`) |
| `Vault13Suit_Female.glb` | `FalloutVault13/Clothes/Vaultsuit/Vault13Suit/FemaleVault13Suit.nif` (`VaultSuitCleanF.BGSM`, `VaultSuitCleanFtrim.BGSM`, `vaultsuitMnumber13.bgsm`) | Traje oficial do Refúgio 13 feminino — vestido automaticamente ao sair da caverna do Templo em Arroyo |
| `Vault13Suit_Armored_Male.glb` | Composto nativo FO4 PBR: `Vault13Suit.nif` + placas/correias de couro assimétricas (`Shoulder_Armor`, `Torso_Straps`, `Arm_Straps_LOW`, `Knee_Pad`) de `Street_Warrior_M.nif`, mantendo o **`13`** amarelo visível nas costas | Traje do Refúgio 13 com Armadura (Armored Vault 13 Jumpsuit) masculino — ativado ao equipar armadura leve/armadura do Refúgio |
| `Vault13Suit_Armored_Female.glb` | Composto nativo FO4 PBR: `FemaleVault13Suit.nif` + placas/correias de couro (`Shoulder_Armor`, `Torso_Straps`, `Arm_Straps_LOW`, `Knee_Pad`) de `Street_Warrior_F.nif` | Traje do Refúgio 13 com Armadura feminino |
| `StreetWarrior_Male.glb` | `FalloutVault13/Clothes/Street_Warrior/Street_Warrior_M.nif` (`Street_Warrior_01/02.BGSM` + `GreaserJacket.BGSM`) | Armadura de Couro clássica estilo Mad Max / Road Warrior (masculina) — pronta para Leather Jacket / Leather Armor |
| `StreetWarrior_Female.glb` | `FalloutVault13/Clothes/Street_Warrior/Street_Warrior_F.nif` | Armadura de Couro clássica estilo Mad Max / Road Warrior (feminina) |

### 2. Cenário, Poço, Cerâmica e Flora Clássica de Arroyo (`Assets/Arroyo/Vault13/`)

| GLB exportado | Origem NIF (Vault 13) | Mapeamento em Arroyo (`ArroyoSceneryCatalog.cs`) |
|---|---|---|
| `V13_ArroyoWell.glb` | `SetDressing/ShadyS_Well/ShadyS_Well.nif` | **Poço da Aldeia de Arroyo** (`PID 33554815`, `well1.frm`) — fiel ao poço clássico de Fallout 1/2 (alvenaria circular, estrutura de madeira, roda de ferro e balde) |
| `V13_ClayBucket.glb` | `SetDressing/ShadyS_Pots/SS_Clay_Bucket.nif` | Vasos/baldes de barro junto às tendas e saída da caverna (`PID 33554814/33554795/33554796/33554804`) |
| `V13_MortarPestle.glb` | `SetDressing/ShadyS_Pots/SS_Mortar_And_Pestle.nif` | Almofariz e pilão tribal (tenda de Hakunin e tendas de ervas — `PID 33554804`) |
| `V13_VaseShort.glb` | `SetDressing/ShadyS_Pots/SS_Vase_Short.nif` | Vaso de barro baixo clássico ao lado das tendas |
| `V13_VaseTall.glb` | `SetDressing/ShadyS_Pots/SS_Vase_Tall.nif` | Ânfora/vaso de barro alto clássico ao lado das tendas |
| `V13_SaguaroCactus01.glb` .. `03.glb` | `Landscape/Trees/SaguaroCactus01..03.nif` | Cactos Saguaro clássicos da Costa Oeste (`PID 33554497`) |
| `V13_OrganPipeCactus01.glb` .. `02.glb` | `Landscape/Trees/OrganPipeCactus01..02.nif` | Cactos Organ Pipe (deserto de Arroyo / Garden / Bridge) |
| `V13_OpuntiaCactus01.glb` .. `02.glb` | `Landscape/Plants/OpuntiaCactus01..02.nif` | Cactos Opuntia / palma do deserto (`PID 33554496/33554497`) |
| `V13_Agave01.glb` .. `02.glb` | `Landscape/Plants/Agave01..02.nif` | Agave do deserto da Califórnia (vegetação baixa de Arroyo) |
| `V13_CreosoteBush01.glb` .. `02.glb` | `Landscape/Plants/CreosoteBush01..02.nif` | Arbustos Creosote autênticos de alta qualidade PBR |
| `V13_JoshuaTree01.glb` .. `02.glb` | `Landscape/Trees/JoshuaTree01..02.nif` | Árvores Joshua secas de alta resolução para a caatinga/deserto |
| `V13_KhanEffigy.glb` | `SetDressing/Khan_Effigy/V13_Jonah_KhanEffigy.nif` | Totem/efígie de ossos e crânios (pronto para props tribais e acampamentos Raiders) |
| `V13_ShadyTable.glb` | `SetDressing/Shadysands/ShadyTable01.nif` | Mesa rústica de madeira (interiores/vilarejos) |
| `V13_ShadyChair.glb` | `Furniture/ShadySands/ShadyChair01.nif` | Cadeira rústica de madeira |
| `V13_Vault13SuitWorld.glb` | `Clothes/Vaultsuit/Vault13Suit/VaultSuitGO.nif` | Item de chão/altar: Traje do Refúgio 13 dobrado (sala final do Templo / inventário no chão) |
| `V13_Stalactite01.glb` .. `02.glb` | `SetDressing/Stalagtite/V13_Jonah_Stalagtite_1..2.nif` | Estalactites de caverna (Templo dos Testes / saída da caverna / cavernas futuras) |
| `V13_WCRockBoulder01.glb` .. `02.glb` | `Landscape/Rocks/WCRockLight/LIGHTWCRock01.nif`, `LIGHTWCRockSmoothBoulder01.nif` | Rochas desérticas da Costa Oeste (variedade adicional para Arroyo/Klamath) |

---

## Tier 2 — Catálogo para Futuros Mapas e Sistemas de Fallout 2 (TO DO)

Todos os caminhos abaixo já estão extraídos e prontos em `D:\FalloutRemakeAssets\Mods\Vault13_FinalBuild\v13final\Data\Meshes\`:

### Armas Clássicas (com animações `.hkx` dedicadas)
- **Pistola 10mm Clássica (Colt 6520):** `Weapons/Mothman/6520Revolver/` (14 NIFs modulares + animações `Meshes/AnimTextData/` / `Animations/`) — *Klamath, Den, Vault 13*
- **SMG 10mm Clássica (H&K MP9):** `Weapons/C110mmSMG/` (18 NIFs modulares + carregadores/silenciadores) — *Den, Raiders, Vault City*
- **Rifle de Caça Clássico (Colt Rangemaster):** `Weapons/Mothman/Rangemaster/` (60 NIFs modulares) — *Klamath (Sulik / Torr / Duntons), Den*
- **Desert Eagle .44:** `Weapons/TFDeagle/` (4 NIFs) — *Den, New Reno*
- **Faca de Combate (Loading Art):** `FalloutVault13/LoadingScreenArt/CombatKnifeLoadingArt.nif`

### Criaturas
- **Pig Rat (Rato-Porco):** `FalloutVault13/Actors/Pigrat/FOLON_PigRat.nif` + `FOLON_Pigrat_PROP.nif` — *Klamath Trapper Town / cavernas de ratos!*
- **Texturas/Swaps de criaturas FO4 (em `FalloutVault13.esm`):** `aaV13_SkinRadAntBlack`, `aaV13_SkinRadAntGlowing`, `aaV13_DLC04_SkinRadRatGlowing`, `aaV13_SkinMutatedWolf_*`

### Kits Arquitetônicos da Costa Oeste
- **Shady Sands / NCR (Adobe):** `FalloutVault13/Architecture/ShadySands/` — 20 peças modulares (`ShSaWall*`, `ShSaCorIn/Out`, `ShSaMid*`, `ShSaOuterWall*`, `ShSaOuterWallGate`, `ShSaMonument`, `ShSaChimney`, `ShSaSign`) — *NCR (Shady Sands em Fallout 2)*
- **Junktown / Barracos:** `FalloutVault13/Architecture/JunktownExt/` — 19 barracos (`JunktownShack01..21`) — *Klamath, The Den, Redding, Broken Hills*
- **Casas de Rancho:** `FalloutVault13/Architecture/RanchHomes/` — 6 casas (`Ranch01..04`, `Ranch02RR`, `Ranch04RR`) — *Modoc, Klamath, NCR*
- **Torre de Vigia:** `FalloutVault13/Architecture/LookoutTower/V13_Rat_LookoutTower.nif` — *Raiders, Den, NCR, Navarro*
- **Interior de Vault 13:** `FalloutVault13/Interiors/Vault/` — 6 placas/portas (`VltWorkshopDOOR01`, `VltSignNav*`), camas `V13_Jonah_VaultBed*.nif`, terminal `VDU_Clean.nif`, esqueleto `SkeletonClothedVaultsuit13.nif` — *Vault 13 / Vault 15 / Vault City*

### Veículos Clássicos
- **Corvega (4 variantes):** `FalloutVault13/Vehicles/Corvega_1..4.nif` (`Corvega_Grey/Red/Rusty.bgsm`)
- **Fallout 1 Coupe / Fallout 2 Truck:** `Fallout1Coupe.nif`, `Fallout2Truck.nif` — *sucatas do Den, Klamath, Modoc e referência para o Highwayman*
- **Caminhão-Tanque:** `FalloutTankTruck/Tanktruck.nif` e `TanktruckWreck.nif` — *San Francisco / estradas*

### Props Icônicos, Mobília e Terreno
- **Pip-Boy 2000:** `Pipboy/CharacterAssets/Pipboy.nif`, `PipboyDusty.nif`, `Props/PipboyMiscItem/PipboyMisc01.nif` + dezenas de materiais em `Materials/Neeher/Pip2000/`
- **Consumíveis & Itens Clássicos:** `Props/Nuka/ClassicNukaBottle*.nif`, `Props/IguanaOnAStick/IguanaStick.nif`, `Props/Waterchip/V13_Rat_WaterChip.nif`, `LoadingScreenArt/LS_{Stimpack01,RadAway,RadX,Mentats,BuffOut,Pyscho,MedX}.nif`
- **Set Dressing:** `V13_Jonah_RadiationKingTV.nif`, `V13_Kayla_CarBench.nif`, `ShadyStove01/02.nif`, `V13_Jonah_ShadyToilet.nif`, `InyoSheriffSign.nif`, `WoodCrate` (5 cores), `Landscape/Roads/` (42 peças de estradas de terra desérticas), `Landscape/Rocks/WCRockLight` (34 peças) e `WCRockDark` (34 peças), `Landscape/Plants/` (13 plantas) e `Landscape/Trees/` (16 árvores/cactos).

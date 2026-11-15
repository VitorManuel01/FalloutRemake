# Ilustrações originais da ficha

O pacote `ui/classic-cards` contém 68 FRMs/68 PNGs de `art/skilldex` do `master.dat` explicitamente autorizado. Ele complementa as lacunas do HRP; não substitui a HUD modernizada nem os counters `USE_THIS`.

Os recursos têm 140×117 pixels e são estáticos. Os PNGs conservam o papel de fundo presente nos FRMs originais; não foram recortados, redesenhados ou gerados. A posição de referência do CE é `(484,309)` no editor de 640×480. A ficha pode adaptá-la mantendo a proporção original.

O [manifesto](../ui/classic-cards/manifest.json) registra o DAT/recurso original, SHA-256 do DAT, FRM, paleta e PNG, dimensões, offsets, FPS, direções e aliases de FID. [bindings.json](../ui/classic-cards/bindings.json) resolve os IDs estáveis por família: `skill`, `special`, `trait`, `folder`, `status` e `derived-stat`. Disponibilidade na biblioteca não implica implementação automática dos estados descritos pela arte.

O plano foi selecionado a partir de `art/skilldex/skilldex.lst` e dos mapeamentos do CE `e97087b`: `gSkillDescriptions/skillGetFrmId`, `gStatDescriptions/statGetFrmId`, `gTraitDescriptions/traitGetFrmId` e `characterEditorDrawCardWithOptions`. As referências por arquivo/símbolo estão em cada registro. Os nomes vêm da lista original, sem reescrever IDs para aproximar o nome da ilustração ao nome da regra.

Reprodução, sem alterar os arquivos da instalação:

```powershell
python tools/HrpInterfacePack/build-character-cards-plan.py --archive 'D:\Games\fallout2\Fallout 2 English\master.dat'
dotnet run --project tools/CharacterCardsPack/CharacterCardsPack.csproj -- --plan tools/HrpInterfacePack/character-cards-source-plan.json --archive 'D:\Games\fallout2\Fallout 2 English\master.dat' --output ui/classic-cards
python tools/HrpInterfacePack/test-character-cards.py
```

A ferramenta separada reutiliza `Program.ExportAsset`, `HrpFrm` e `RgbaPng` do conversor existente, preservando suas verificações e registrando um prefixo virtual próprio `res://ui/classic-cards/`. O arquivo original é aberto exclusivamente para leitura. O teste independente confere os 68 PNGs com a biblioteca padrão Python: hashes, CRCs, RGBA8, zlib, dimensões nativas, transparência e os vínculos lógicos, incluindo os 18 skills e sete SPECIAL.

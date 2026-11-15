# Rostos da seleção de personagens

O rosto aprovado de Narg vem do trabalho FO4 de Claude e permanece separado deste pacote. Enquanto Mingan e Chitsa ainda não possuem aparências FO4 próprias aprovadas, a seleção utiliza seus retratos originais como fallback explicitamente identificado.

O [CE `character_selector.cc`](https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/character_selector.cc) vincula os GCDs `combat`, `stealth` e `diplomat` aos FIDs de interface 201, 202 e 203. O `intrface.lst` local confirma os FRMs correspondentes. A leitura dos nomes nos GCDs confirma **Mingan → stealth.frm** e **Chitsa → diplomat.frm**; nomes de enum históricos do CE não substituem essa identidade dos dados.

Somente `art/intrface/stealth.frm` e `art/intrface/diplomat.frm` foram extraídos para [ui/classic-portraits](../ui/classic-portraits/manifest.json). O arquivo `master.dat` foi aberto somente para leitura e seu SHA-256 é exigido pelo plano/exportador. Cada registro preserva hashes do arquivo de origem, FRM, paleta, GCD e PNG, FID, offsets, FPS e aliases das direções.

Cada FRM é uma imagem estática de **592×260**, contendo o CRT inteiro e a face à esquerda. O CE desenha essa imagem em `(27,23)`; não é correto esticar o CRT inteiro dentro do quadrado destinado apenas ao rosto FO4. `CharacterSelectionWindow` preserva a composição completa desses dois retratos sob os textos da ficha/biografia.

Reprodução:

```powershell
python tools/HrpInterfacePack/build-character-portraits-plan.py --archive "D:\Games\fallout2\Fallout 2 English\master.dat"
dotnet run --project tools/CharacterPortraitsPack/CharacterPortraitsPack.csproj -- --plan tools/HrpInterfacePack/character-portraits-source-plan.json --archive "D:\Games\fallout2\Fallout 2 English\master.dat" --output ui/classic-portraits
python tools/HrpInterfacePack/test-character-portraits.py
```

O exportador reutiliza `HrpInterfacePack` para decodificação FRM/PNG e não modifica os pacotes anteriores. A verificação independente confere os dois PNGs, todos os CRCs, descompressão zlib, dimensões, transparência, hashes e a identidade personagem/FID. Trocar futuramente esses retratos por versões FO4 exige o modelo próprio de cada personagem; Narg nunca é mostrado como substituto de Mingan/Chitsa.

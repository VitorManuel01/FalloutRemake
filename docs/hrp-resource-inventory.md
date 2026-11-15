# Inventário e conversão de recursos do HRP

Inventário realizado antes da implementação da biblioteca, em 13/11/2026. Escopo: recursos efetivamente distribuídos no instalador local `Fallout2_High_Resolution_Patch_4.1.8.exe`; a presença de um arquivo numa instalação modificada não foi usada como prova suficiente de origem.

## Procedência

A listagem 7-Zip do instalador contém quatro membros: `f2_res.ini`, `f2_res.dat`, `f2_res_Config.exe` e `f2_res.dll`. O DAT embarcado foi lido pelo stdout do 7-Zip, sem executar o instalador ou extrair sprites para disco, e comparado byte a byte ao DAT instalado.

- Instalador SHA-256: `5b3157ffde32a1c5ed2716eec1f2f903a70b04737954c8a4c58252c19db8a242`.
- DAT instalado/embarcado SHA-256: `3d5b06e34876c85ab658f0a9f45add39091420f2db670794154ce8a2f51cb87d`.
- O changelog local `f2_res_change.log`, V3.0 de 21/05/11, declara na linha 132 que a arte e os arquivos Hi-Res passaram a ser distribuídos em `f2_res.dat`.
- A igualdade com o instalador local está comprovada. Não se afirma uma autenticação independente do publicador ou assinatura digital do instalador.

`ui/hrp/manifest.json` registra o par de fontes e hashes exigido pelo exportador. Cada asset possui `id` legível, `stableId` estável, `sourcePack`, arquivo/recurso original, hashes do DAT/FRM/paleta/PNG, dimensões, FPS, action frame, offsets de direção e de quadro. O ID estável HRP tem o formato `hrp:art/intrface/hr_menu_bg`; cada imagem usa ainda seu offset original como identidade. Essa identificação pode ser mantida ao trocar a textura por uma versão ampliada futuramente, preservando `logicalWidth`/`logicalHeight` e offsets.

## Recursos encontrados

O pacote possui **177 entradas**: **16 FRM**, **155 EDG** de limites de mapas e **6 MSG**. Os 15 FRM em `art/intrface` são estáticos (um quadro, FPS 0), com seis direções apontando para os mesmos dados; a biblioteca gera um PNG por imagem única e mantém esses aliases no manifesto.

| Recurso HRP | Dimensão nativa | Uso disponível |
|---|---:|---|
| `hr_alltlk` | 640×480 | Fundo/borda de diálogo adicionado pelo HRP |
| `hr_iface_800` | 800×99 | Barra ampliada; não substitui a HUD modernizada |
| `hr_iface_chi_800` | 800×99 | Variante chinesa da barra |
| `hr_iface_select` | 190×110 | Prévia/seleção da interface nas opções |
| `hr_ifacelft1`, `hr_ifacerht1` | 640×99 | Laterais metálicas |
| `hr_ifacelft2`, `hr_ifacerht2` | 640×100 | Laterais de couro |
| `hr_mainmenu` | 1024×768 | Fundo do menu principal em resolução maior |
| `hr_menu_bg`, `hr_menu_bg_chi` | 191×242 | Placas do menu; variante normal e chinesa |
| `hr_options_bg` | 217×119 | Superfície auxiliar do controle de opções HRP |
| `hr_options_up`, `hr_options_dn` | 182×33 | Estados normal/pressionado do botão de opções |
| `hr_scrn_bg` | 640×480 | Fundo da tela de configuração de resolução |
| `art/tiles/grid000` | 80×36 | Grade de mapa; não é uma interface de usuário |

Caminhos convertidos: `res://ui/hrp/art/intrface/<nome>.png` e `res://ui/hrp/art/tiles/grid000.png`. Os EDG e MSG são catalogados com hash e categoria, sem serem convertidos ou confundidos com skins de interface.

## Ausências e prioridade

O HRP deste instalador não fornece skins próprias de inventário, Pip-Boy, ficha, mapa local/mundial, Skilldex, cursores, ícones gerais de itens, fontes ou paletas. A DLL referencia vários recursos vanilla (`INVUPOUT`, `INVDNOUT`, `MAINMENU`, `MENUUP`, `LILREDUP` etc.), mas referenciar um nome não significa fornecer esse sprite no pacote.

No refino posterior autorizado, as cinco fontes vanilla AAF presentes (`font0.aaf`–`font4.aaf`) foram convertidas separadamente para atlas RGBA e BMFont, com métricas, caracteres/aliases e hashes em `ui/classic/fonts/manifest.json`. Os cinco FONs inventariados continuam sem conversão. As fontes não entram na contagem de FRMs da biblioteca. [Formato, procedência e uso](classic-ui-fonts.md).

Após receber esse inventário, o usuário autorizou explicitamente o uso de vanilla para o que o HRP não oferece. A prioridade é:

1. Componentes modernizados aprovados `USE_THIS`.
2. Recursos comprovados do HRP, registrados em `ui/hrp` como `Fallout2HighResolutionPatch`.
3. Seleções vanilla explicitamente listadas, registradas separadamente em `ui/classic` como `Fallout2Vanilla`.

A biblioteca HRP nunca faz fallback de sprites para outro DAT. O modo vanilla exige um plano explícito com arquivo e caminho de cada recurso, aceita apenas `master.dat`/`patchNNN.dat` e recusa rotular o HRP ou um mod arbitrário como vanilla. Os recursos de barra/laterais do HRP foram inventariados para referência e complementação; sua existência não autoriza substituir a HUD `USE_THIS`.

## Paleta, escala e transparência

O instalador HRP não inclui `color.pal`. A conversão usa `master.dat/color.pal` exclusivamente como dependência externa de decodificação, com procedência e hash próprios. Isso não transforma a paleta em um asset fornecido pelo HRP e não introduz sprites vanilla na biblioteca HRP.

O exportador reutiliza `IndexedPalette.Decode` existente: canais RGB de 6 bits são expandidos por `<< 2`, índice 0 resulta em alpha 0 e os demais índices em alpha 255. Os PNGs são RGBA8 sem perdas e preservam dimensões nativas. Nas superfícies desenhadas originalmente como fundos opacos, a apresentação deve acrescentar uma base preta opaca sob o PNG; a biblioteca não altera destrutivamente os pixels de índice zero.

`f2_res.ini`, linhas 127–143, separa o espaço da barra do viewport, escolhe laterais preta/metálica/couro, define sua orientação em relação às bordas da tela e permite ampliar somente a área de texto. `IFACE_BAR_WIDTH=640` mantém a largura clássica; o arquivo instalado seleciona 800. Esses parâmetros são referências de organização; a implementação do remake mantém os módulos e a arte modernizada aprovados.

## Exportador e reprodução

`tools/HrpInterfacePack` é um console .NET 8 separado. Ele referencia os importadores existentes por `Compile Link`, sem modificar `src/Import`; usa `DatArchive` diretamente e não usa a resolução de prioridades/fallback de `GameData`.

```powershell
dotnet run --project tools/HrpInterfacePack/HrpInterfacePack.csproj -- --self-test

dotnet run --project tools/HrpInterfacePack/HrpInterfacePack.csproj -- `
  --archive "D:\Games\fallout2\Fallout 2 English\f2_res.dat" `
  --installer "D:\Games\fallout2\Fallout 2 English\Fallout2_High_Resolution_Patch_4.1.8.exe" `
  --palette-archive "D:\Games\fallout2\Fallout 2 English\master.dat" `
  --palette-resource color.pal --output "D:\Dev\FalloutRemakeCodex\ui\hrp"
```

O modo de seleções vanilla usa `--source-pack vanilla --plan <plano.json> --palette-archive <master.dat> --output <worktree>/ui/classic`. O plano possui `assets` com `id`, `resource`, `archive`, `role` e `expectedArchiveSha256` opcional. Fontes repetidas/ambíguas e recursos ausentes são recusados, sem procurar silenciosamente em outro arquivo.

O plano reproduzível da seleção atual está em `tools/HrpInterfacePack/vanilla-source-plan.json`: **154 FRM únicos**, que resultam em **201 PNGs** ao preservar os quadros de `wait` (10 FPS/7 quadros), `wait2` (10 FPS/6), `wmdial` (FPS 0/24) e `wmcarmve` (FPS 0/14). FPS 0 é mantido; a biblioteca não transforma automaticamente esses seletores de quadro em animações temporizadas. `karmafdr.frm` aparece originalmente nos FIDs 38 e 178 da lista de interface; os aliases são preservados na seleção e no manifesto, com uma única textura. Essa seleção não atribui procedência HRP aos sprites vanilla.

Cada asset vanilla retém os metadados completos do plano em `selectionMetadata`, além de `originalFid`, `originalFidIndex`, `originalFidAliases`, `aliases`, `references`, `categories`, `roles` e `nativeRect` quando presentes. IDs originais não foram alterados. As identidades estáveis usam `vanilla:art/intrface/<nome>` e identidades de imagem por offset de quadro; elas permanecem independentes da futura resolução de uma textura substituta.

`visualState` e `visualStateEvidence` registram somente o estado comprovado: os botões pequenos vermelhos, opções de menu e Skilldex têm referência ao código CE; os demais estados individuais permanecem `unknown` quando não verificados. Em particular, `skldxoff`/FID120 é normal e `skldxon`/FID119 é pressionado, conforme a ordem dos buffers em `skilldex.cc:350–351`. Nomes contendo `on`, `off`, `up` ou `down` não bastam como prova de função. FRMs com múltiplos quadros e FPS 0 são classificados como quadros selecionados por estado.

Os testes próprios verificam FRM estático/multiframe, aliases, offsets assinados, corrupção/truncamento, índice transparente, canais da paleta existente, CRCs PNG, descompressão independente dos scanlines RGBA, hashes de procedência e separação explícita das seleções vanilla. O exportador não substitui a validação visual in-engine realizada pela integração da apresentação.

Verificação independente por Python padrão em `.local/interface-pack-png-verification.json`: **217 PNGs** (16 HRP + 201 vanilla) tiveram SHA-256, CRC de todos os chunks, IHDR RGBA8, descompressão zlib, dimensões nativas e contagem de pixels transparentes conferidos contra os manifestos.

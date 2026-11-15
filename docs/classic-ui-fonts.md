# Tipografia original para refino de interface

O conversor `tools/HrpInterfacePack/export-classic-fonts.py` lê exclusivamente o `master.dat` vanilla explicitamente selecionado e verificado por SHA-256. Não consulta outro DAT, não modifica a instalação e não substitui os PNGs `USE_THIS` ou os FRMs anteriormente convertidos.

```powershell
python tools/HrpInterfacePack/export-classic-fonts.py --archive 'D:\Games\fallout2\Fallout 2 English\master.dat'
```

`ui/classic/fonts/manifest.json` registra cada AAF, hash do DAT e do recurso original, métricas, offsets de 256 glifos, atlas PNG/BMFont e hashes de saída. Os cinco AAFs presentes foram convertidos; os cinco FONs inventariados permanecem sem conversão. Isso é uma biblioteca de fontes, separada da contagem de FRMs/PNGs de interface.

| ID do CE | Recurso | Tamanho nativo | Altura de linha | Uso verificado no CE |
|---|---|---:|---:|---|
| 100 | `font0.aaf` | 9 | 12 | Fonte disponível; sem novo uso atribuído automaticamente |
| 101 | `font1.aaf` | 9 | 10 | Texto pequeno da ficha |
| 102 | `font2.aaf` | 24 | 28 | Fonte disponível; sem novo uso atribuído automaticamente |
| 103 | `font3.aaf` | 16 | 20 | Stencil dos títulos e botões de Skilldex, menu e ficha |
| 104 | `font4.aaf` | 22 | 26 | Fonte disponível; sem novo uso atribuído automaticamente |

As métricas vêm do AAF: assinatura `AAFF`, campos big-endian e tabela de glifos seguida dos pixels. A forma, a largura, o alinhamento inferior e os espaçamentos são preservados. Os níveis 0–7 de mistura do AAF são convertidos em alfa `nível/7`; o nível 8 presente em `font0.aaf` fica opaco. O Godot compõe RGBA, portanto a quantização da paleta do CE e o brilho global do jogo original não são reproduzidos integralmente.

Referências primárias: [leitura e desenho dos AAF no CE](https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/font_manager.cc), [mistura de cores](https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/color.cc), [uso no Skilldex](https://github.com/alexbatalov/fallout2-ce/blob/e97087b9582f37075db347a89898887320753f8b/src/skilldex.cc).

O mapa de bytes original é interpretado como Windows-1252. Acentos portugueses existentes utilizam seus glifos originais. Apenas caracteres ausentes recebem aliases explícitos sem acento ou de pontuação; cada alias e seu byte original constam do manifesto. Nenhum desenho de glifo novo foi inventado.

`ClassicUiFonts.Get(101/103)` constrói o `FontFile` a partir do atlas PNG, métricas e mapa Unicode explícito do manifesto, usando a API pública de cache de glifos do Godot. Não depende do importador BMFont: o importador da versão 4.7.2 usada neste projeto apresentou erros de inicialização de RID ao serializar o cache. Os metadados BMFont interoperáveis são preservados como `fontN.bmfont.txt`, sem provocar importação automática. `NativeSize` e `LineHeight` retornam as métricas; `Apply(Control, id)` aplica fonte e tamanho nativo a um controle, incluindo variantes de `RichTextLabel`, e registra `font_asset_id`. A composição continua usando coordenadas e escala uniformes da tela. `Release()` libera o cache durante o encerramento depois de remover os nós que usam as fontes.

Os counters modernos `USE_THIS` têm prioridade nos números do Skilldex e SPECIAL. A presença de `bignum.frm` na biblioteca e seu uso no CE não autorizam aplicá-lo sobre os counters modernizados escolhidos pelo usuário.

Validação do conversor: `python tools/HrpInterfacePack/test-classic-fonts.py` aprovou três grupos de fixtures: métricas/offsets big-endian; recusa de assinatura, truncamento e limites inválidos; verificação independente de CRC/zlib dos PNGs, níveis de cobertura dos pixels, baseline/avanço, aliases explícitos e hashes dos arquivos produzidos. `Godot --headless --path . --script tools/HrpInterfacePack/validate-classic-fonts.gd` aprovou as cinco fontes e 1.351 glifos Unicode, conferindo a existência de cada glifo e os avanços/altura exatos da frase portuguesa de teste. A renderização nas telas reais é validada separadamente pelo runner de apresentação.

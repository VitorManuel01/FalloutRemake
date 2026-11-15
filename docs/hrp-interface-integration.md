# Integração das interfaces HRP e clássicas

Implementação de apresentação na worktree `D:\Dev\FalloutRemakeCodex`, em 13/11/2026. A prioridade acordada é **HUD modernizada `USE_THIS` → HRP verificado → vanilla registrado para as lacunas**. O [inventário anterior à implementação](hrp-resource-inventory.md) distingue os recursos fornecidos pelo patch dos arquivos apenas presentes na instalação.

## Biblioteca e procedência individual

O [catálogo consolidado](../ui/interface-library/assets.json) registra **240 FRM únicos / 287 PNGs**: 16 FRM/16 PNGs do HRP, 154 FRM/201 PNGs vanilla da interface e 68 FRM/68 PNGs de ilustrações clássicas da ficha e dois retratos clássicos (Mingan/Chitsa). Há mais cinco atlas de fontes AAF, totalizando 292 PNGs convertidos. O alias original `karmafdr` ocupa dois FIDs, mas compartilha um FRM. Não se atribui procedência HRP aos sprites vanilla.

Cada registro contém `stableId`, pacote, caminho do DAT e do recurso, hashes do arquivo-fonte/FRM/paleta/PNG, dimensão nativa, FPS, action frame, offsets de direção e quadro, aliases e FIDs quando disponíveis, estados visuais comprovados e referências CE. `integration` informa se o recurso possui uso ativo e quais símbolos/roles o utilizam ou se permanece apenas disponível na biblioteca. As seis direções que compartilham imagem conservam seus aliases; `uniquePngCount` evita confundi-las com seis imagens distintas.

Os manifestos [HRP](../ui/hrp/manifest.json), [interface vanilla](../ui/classic/manifest.json), [ilustrações](../ui/classic-cards/manifest.json) e [fontes](../ui/classic/fonts/manifest.json) são as fontes canônicas dessa procedência. Os planos explícitos registram a seleção, sem fallback silencioso entre arquivos. O catálogo consolidado é reproduzido sem ler a instalação original:

```powershell
python tools/HrpInterfacePack/build-interface-catalog.py
```

Esse comando verifica os hashes dos PNGs contra os manifestos e atualiza somente `ui/interface-library/assets.json`. Depois de alterar um vínculo de uso, execute-o novamente. A declaração de uso em `catalog.json` deve corresponder a código ativo; disponibilidade, seleção/exportação e integração não são equivalentes.

O HRP instalado foi comparado byte a byte ao `f2_res.dat` contido no instalador local 4.1.8, sem executar o instalador. Os dois hashes são exigidos pelo exportador. Isso comprova igualdade com o pacote local, sem alegar autenticação independente do publicador. O patch não fornece `color.pal`: essa dependência de decodificação vem de `master.dat`, identificada separadamente por hash. Os arquivos da instalação permanecem intactos.

## Telas e ações existentes

| Interface | Origem visual aplicada | Comportamento ligado ao projeto |
|---|---|---|
| Menu da HUD | HRP `hr_menu_bg`, `hr_options_bg`, `hr_options_up/dn` | Cinco opções: SAVE GAME, LOAD GAME, PREFERENCES, EXIT GAME, DONE; novo jogo permanece nas opções e no atalho N |
| Opções | HRP `hr_scrn_bg` e botões | Escala da HUD, cinto, inspeção/debug, resolução e diretório de dados |
| Inventário | Vanilla `invbox` | Mesmas árvores, detalhes, equipamento, quantidades e operações existentes; controles adicionais em gaveta |
| Saque | Vanilla `loot` | Mesma transferência de itens, limites de carga e devolução |
| Ficha / criação | Vanilla `edtredt` / `edtrcrte`, cards e fontes originais; counters `USE_THIS` | SPECIAL, condições, estatísticas, pontos/perícias, abas PERKS/KARMA/KILLS e seleção de personagem |
| Pip-Boy | Vanilla `pip` | Consulta dos dados existentes da sessão; abre mapa, descanso e temporizadores existentes |
| Mapa | Vanilla `automap` | Projeção do mapa atual e seletor de detalhe alto/baixo; scanner indisponível fica desativado |
| Skilldex | Vanilla `skldxbox`, `skldxoff/on` | Percentuais e ações existentes; perícias não implementadas permanecem desativadas |
| Salvar/carregar | Vanilla `lsgame` | Seleção do checkpoint já existente; não cria múltiplos slots nem altera o schema |
| Cursor | Vanilla `stdarrow`, `wait` | Seta e sequência FRM de espera; a mira de combate modernizada mantém prioridade |
| Conversas do Templo / Anciã | HRP `hr_alltlk` | Respostas no CRT e escolhas inferiores; avisos e callbacks existentes de ensaio/consulta preservados |

O fundo de menu inicial HRP `hr_mainmenu`, variantes chinesas, prévia de seleção e prolongamentos HRP permanecem disponíveis sem substituir o fluxo inicial ou os módulos modernizados. O catálogo identifica 101 FRMs com uso ativo ou condicionado à seleção e os demais disponíveis na biblioteca. Ícones de itens continuam usando o decodificador já existente `InventoryArt`, sem criar um segundo sistema de carregamento.

O catálogo registra cinco fontes AAF convertidas para atlas/BMFont e cinco FONs apenas inventariados. As fontes originais 101/103 fornecem texto pequeno e stencil de títulos/botões; formas, métricas, offsets e aliases explícitos de caracteres constam no [registro de tipografia](classic-ui-fonts.md). A composição RGBA não reproduz a quantização/brilho global da paleta do CE. A biblioteca inclui sprites ainda não usados para futuras integrações; a exportação não implementa automaticamente a funcionalidade sugerida pelo nome de um recurso.

## Composição e preservação da HUD

[ClassicInterfaceAssets](../src/Preview/ClassicInterfaceAssets.cs) resolve roles explícitos e fornece textura, dimensão lógica e origem. [NativeInterfaceCanvas](../src/Preview/NativeInterfaceCanvas.cs) desenha e posiciona controles em coordenadas nativas com escala uniforme; [ClassicNativeDialogCanvas](../src/Preview/ClassicNativeDialogCanvas.cs) adapta as janelas existentes. [ClassicInterfaceSkin](../src/Preview/ClassicInterfaceSkin.cs) fornece os estados de botão HRP. Eventos continuam nos sistemas C# existentes; os fundos não criam uma segunda sessão ou roteamento de itens.

Os PNGs são RGBA8; índice 0 recebe transparência. Uma base preta sob superfícies originalmente opacas evita mostrar o mundo através de pixels de índice zero. A arte usa filtro nearest e ajuste uniforme; recortes de hotspots são calculados a partir das dimensões lógicas, inclusive quando a textura física for ampliada.

As únicas mudanças solicitadas na HUD principal são o cinto estendido por padrão, a fonte do monitor reduzida para 30 na calibração nativa e o resumo de mensagens. A expansão mantém os controles no mesmo tamanho e amplia a região de texto/couro; não estica a HUD inteira nem usa a barra HRP para substituir o conjunto aprovado. Nenhum PNG `USE_THIS` é substituído. Mensagens de passos, contagem de hexes, AP e diagnóstico deixam o monitor do jogador; o histórico técnico detalhado permanece separado. Dano, observação e eventos relevantes continuam visíveis.

O HRP original possui opções de separação do viewport/barra, largura 640/800, orientação e prolongamentos preto/metálico/couro. Essas soluções foram inventariadas como referência de organização. A implementação preserva a arquitetura modular 2.5D aprovada, sem alegar que todos os modos do executável HRP foram portados.

## Troca futura por upscale

Adicione uma nova imagem em diretório próprio e registre seu caminho em [overrides.json](../ui/interface-library/overrides.json). Nunca sobrescreva os PNGs convertidos nem os arquivos `USE_THIS`.

```json
{
  "schemaVersion": 1,
  "replacements": {
    "vanilla:art/intrface/invbox": "res://ui/upscaled/invbox.png",
    "vanilla:art/intrface/wait@offset0": { "path": "res://ui/upscaled/wait-frame0.png" }
  }
}
```

O primeiro formato troca somente o quadro zero do asset. O ID de imagem `@offsetN` troca aquele quadro e tem prioridade sobre o ID do asset; obtenha o offset real no catálogo em vez de assumir que seja um índice sequencial. As direções que apontam para a mesma imagem compartilham a substituição. Caminhos precisam existir como recursos `res://` importados pelo Godot; erros de registro são recusados explicitamente.

As dimensões lógicas, retângulos e temporização continuam sendo os originais, independentemente da resolução física da nova textura. Preserve proporção, alinhamento, área útil e transparência em cada substituição. O registro original permanece como referência para comparar a qualidade e rastrear a fonte; o hash dele não é reescrito para fingir que um upscale é o arquivo original.

## Escopo da validação

O exportador possui testes próprios de FRM/PNG e procedência. A verificação independente já registrada no [inventário](hrp-resource-inventory.md) conferiu os 217 PNGs. A rotina in-engine `--interface-assets-test` em [InterfaceAssetsChecks](../src/Preview/InterfaceAssetsChecks.cs) cobre decodificação, hashes, dimensões, precedência, preservação `USE_THIS`, animação do cursor e callbacks das janelas. Resultados só devem ser declarados aprovados após executar essa rotina e inspecionar as capturas.

Execute a suíte de domínio antes/depois de mudanças C# e use Godot `--headless` para os testes sem imagem. Para capturas, use exclusivamente `tools/Run-QuietGodot.ps1` com `-Check InterfaceAssets`, que isola a instância de teste do desktop de entrada. Testes de apresentação e fixtures não comprovam uma campanha completa, implementações ausentes de perícias, scanner, áudio/talking heads, múltiplos slots de save ou fidelidade tipográfica ainda não portados.

Validação executada em 13/11/2026:

- Build .NET: zero avisos e erros; suíte de domínio antes/depois: 567 grupos aprovados; conversor: quatro grupos aprovados.
- Godot headless: `INTERFACE_ASSETS_TEST_OK`, incluindo SHA-256/dimensões dos 217 PNGs, 49 fontes `USE_THIS`, animação do cursor, operações de bolsa/saque e regressões existentes de criação/ficha e progressão Templo–Arroyo.
- Capturas isoladas em 1440×900: `InterfaceAssets` aprovado, incluindo conversas do Templo e Anciã, transferência de itens e gasto de pontos na ficha. Evidência local: `.local/interface-verified.json` e `.local/interface-verified.*.png`.
- Capturas isoladas em 1280×720: `InterfaceLayout` aprovado (nove telas principais). Essa rotina curta não repete as fixtures de progressão. Evidência: `.local/interface-1280.json`.
- Os runners confirmaram desktop de entrada `Default` antes e depois. Os testes não abriram o jogo no desktop ativo.
- Regressões finais: `--modular-hud-test` aprovado em headless; `CombatTargets` aprovado no runner isolado, incluindo silhueta por trás de parede original, mira e ausência de HP flutuante. Evidências: `.local/hrp-modular-regression.log` e `.local/interface-combat-regression.json`.

As capturas levaram à correção da distribuição automática de filhos de `AcceptDialog`, do recorte de rótulos e da ordem de desenho das escolhas de diálogo. Os controles adicionais da bolsa ficam na gaveta **Ações e origem do item**; a criação mantém o editor existente em área rolável compacta, com os botões SPECIAL da arte ligados aos mesmos valores e validadores.

## Refinamento pelas referências visuais

O Skilldex usa stencil original, números de três casas e CANCEL com sprites normal/pressionado do botão vermelho. Sua janela abre alinhada acima do botão correspondente da HUD. O menu reorganiza cinco placas HRP sem esticá-las e usa a superfície HRP de opções como moldura em nove regiões. Textos decorativos seguem a instalação inglesa usada como fonte e as referências fornecidas.

Por instrução explícita do usuário, **Skilldex, SPECIAL e pontos de perícia usam os counters aprovados de 0 a 9**, pelo mesmo `HudDigitCounter` da HUD. SPECIAL/pontos possuem duas casas; Skilldex possui três. O número não é texto de fonte nem `bignum.frm`. O catálogo registra individualmente os dez PNGs em `approvedCounterAssets`; nenhum arquivo `USE_THIS` foi alterado.

A ficha distribui nome/idade/sexo, descritores SPECIAL, HP/lesões, estatísticas derivadas, nível/XP e as abas PERKS/KARMA/KILLS em coordenadas nativas. Percentuais, compras de perícias e cancelamento permanecem ligados a `SkillSpending`. Uma projeção somente de leitura da sessão alimenta HP, karma/reputação e criaturas derrotadas, com nomes e contagens separados. Descrições usam MSGs originais; as ilustrações usam vínculos verificados de [cards](character-cards.md). A prévia reutiliza agora o Narg FO4 aprovado, em mundo 3D isolado. Clicar na miniatura abre/recolhe a vista grande; arrastar gira. A seleção e criação são telas separadas. [Origem, fluxo e testes](character-selection-and-preview.md).

O estado de radiação não possui modelo na sessão e fica escurecido, com tooltip explícito. RACE/STYLE não ganham controles fictícios. PRINT copia a ficha como texto somente após clique explícito e informa isso no tooltip. O cache de glifos usa a API pública do Godot: [métricas, procedência e limitação do importador](classic-ui-fonts.md).

Evidência desta rodada: `.local/refine-verified.json` aprovou callbacks, compras/reembolsos e persistência, incluindo abas e contadores de mortes. `.local/refine-final.json` e `.local/refine-1280.json` registram capturas 1440×900 e 1280×720, incluindo a transição do botão CANCEL, os zeros à esquerda e os mesmos counters `USE_THIS` nas duas telas.

Fechamento da rodada: `.local/refine-before.log` e `.local/refine-after.log` confirmam 567 grupos antes/depois; `.local/refine-build.log` registra zero avisos/erros. O layout também passou em headless (`.local/refine-final-headless.log`) e o laboratório modular passou nos cliques/animações com os comportamentos padrão preservados (`.local/refine-hud-regression.json`). Os verificadores independentes aprovaram 68 cards e as cinco fontes. Nenhum arquivo de `src/Import`, `src/Geometry`, `src/Runtime` ou `Assets/` foi alterado por este refinamento.

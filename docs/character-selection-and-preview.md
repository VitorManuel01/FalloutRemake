# Seleção, criação e prévia do personagem

A seleção e a criação usam telas separadas, preservando GCD/BIO, regras e transações existentes. `CharacterSelectionWindow` usa `pickchar` e os três premades originais. TAKE inicia um novo jogo; MODIFY abre um rascunho preenchido; CREATE CHARACTER abre um rascunho vazio; BACK fecha. CANCEL do editor retorna à seleção. Apenas a confirmação inicia a partida. Callbacks antigos são recusados por identidade da janela e token da sessão.

O editor distribui os mesmos controles em coordenadas nativas: nome/idade/sexo, SPECIAL, descritores, HP/estatísticas, 18 perícias e 16 traits, cards e counters `USE_THIS`. Permanecem as regras de 40 pontos, até dois traits e exatamente três tags. RACE/STYLE e a escolha de vários modelos estão adiados conforme pedido do usuário; não há seletores fictícios.

## Narg de Fallout 4

Foi reutilizado o trabalho aprovado do Claude em `D:\Dev\FalloutRemakeClaude`, revisão `5264944`, com integração humana em `05aea67`. A fonte é `D:\FalloutRemakeAssets\Characters\Narg\fo4_npc\Narg_game.glb`, idêntica ao modelo FO4 da worktree Claude: 86.720.668 bytes, SHA-256 `206a9487693fa8d0478ba40a1035ab7f79d3c2229ee534955d90e01f54aed431`. O Narg Tripo antigo não é a fonte desta prévia.

O preset aprovado é Nate / `MQ101PlayerSpouseMale`, com `HairMale16`, pele 6 e sem barba. O retrato usa o render existente `renders/nate_01.face.png`, sem gerar outro rosto. A imagem original, de 1200×600, permanece intacta; `AtlasTexture` seleciona a região frontal `(100,150,450,450)`. Mingan/Chitsa usam provisoriamente suas faces clássicas, identificadas separadamente no [registro dos retratos](character-selection-portraits.md).

O GLB é autocontido: 15 meshes, 22.971 vértices referenciados pelos primitives, 32.335 triângulos, 13 materiais, 30 imagens embutidas, 144 joints e 21 animações. Fonte, hashes, geometria, roupa e usos constam de [manifest.json](../ui/characters/manifest.json), referenciado pelo catálogo agregado. Não houve conversão ou alteração do modelo.

As cópias locais ficam em `ui/characters/fo4/`, ignoradas pelo Git. Reproduza o preparo com:

```powershell
./tools/Stage-CharacterPresentation.ps1
```

O script verifica os hashes antes de copiar e preserva destinos diferentes. O projeto ainda precisa da importação Godot desses novos arquivos. Os GLBs/.import consolidados em `Assets/`, a instalação de Fallout 2 e a worktree Claude não são alterados por esta integração de UI.

## Modelo grande e miniatura interativos

`CharacterModelPreview` mantém o Narg FO4 num `SubViewport` com mundo, iluminação, câmera e animação Idle próprios. Os anexos de lança ficam ocultos. A ficha e a criação abrem compactas, com uma miniatura. **Clicar na miniatura abre ou recolhe a prévia grande à direita**. A lateral começa oculta e não ocupa espaço; a janela amplia somente quando a pessoa abre a prévia e recupera seu tamanho ao recolher. As duas vistas sincronizam a mesma textura/instância de apresentação; não duplicam o ator nem afetam o modelo do mundo.

O giro automático é de 0,3 rad/s e continua na miniatura quando a lateral está recolhida. Arrastar horizontalmente modifica somente a perspectiva da prévia; durante o arraste e por dois segundos depois, o giro automático pausa. Arraste não abre/recolhe a lateral: o clique é identificado com limiar de movimento de quatro pixels lógicos. O controle consome seus eventos e mantém a imagem recortada ao próprio retângulo. A renderização usa quatro vezes a resolução lógica e é reduzida com filtro linear. Os demais sprites e fontes mantêm sua apresentação nativa.

O traje atualmente exibido é o já embutido e validado no GLB: `Arroyo_Wildman`, `Arroyo_Warrior_PackChest04` e `Arroyo_Warrior_CrossStraps`. A fonte do Claude ainda não possui troca visual dessas peças por cada armadura do inventário; não se afirma implementação desse mapeamento. A seleção futura de outras aparências permanece fora desta etapa.

## Verificação

`CharacterPresentationChecks` exercita giro automático, pausa durante arraste, liberação e sincronização entre miniatura e prévia grande. Confere também que a câmera do mundo e o checkpoint permanecem iguais. `CharacterPreviewChecks` cobre TAKE/MODIFY/CREATE/BACK, rascunhos, callbacks antigos e as validações 40/2/3 existentes. As rotinas `InterfaceLayout` e `InterfaceAssets` produzem capturas exclusivamente pelo runner de desktop isolado.

Evidências locais: `.local/character-large-final.json` aprovou a regressão completa de seleção/criação/perícias e progressão já existente. `.local/character-toggle-final.json` e `.local/character-toggle-1280.json` validam a interação atual: lateral inicialmente oculta, drag sem abrir, clique para expandir/recolher e miniatura sincronizada, em 1440×900/1280×720. `.local/character-selection-build.log` registra build sem avisos/erros e `.local/character-selection-before.log`/`character-selection-after.log` registram 567 grupos antes/depois. Capturas `character-create.png` mostram a tela compacta; `character-create-rotated.png` mostram a expansão explícita pelo teste. Dados, câmera do mundo e PNGs `USE_THIS` permanecem preservados.

A integração posterior dos modelos na cena de jogo está documentada em [fo4-world-integration.md](fo4-world-integration.md), com registro separado dos GLBs e eventos mundiais. Ela preserva a apresentação de UI descrita acima.

Atualização de 14/11/2026: os três retratos anexados substituem as imagens anteriores do seletor. Ficha e mundo usam Narg, Mingan ou Chitsa por identidade GCD; o catálogo ativo agora é appearances.json. O preparo atual dos modelos usa Stage-Fo4WorldModels.ps1. [Implementação e limites](character-appearance-selector.md).

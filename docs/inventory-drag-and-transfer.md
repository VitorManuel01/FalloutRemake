# Inventário e transferência por arrastar e soltar

Implementação na worktree `D:\Dev\FalloutRemakeCodex`, a partir das quatro referências do usuário de 14/11/2026.

## Interface

O inventário usa `invbox.frm` em suas coordenadas originais: lista gráfica à esquerda, prévia FO4 do personagem, monitor de SPECIAL/HP/proteções/peso e espaços ARMOR/ITEM1/ITEM2. As mãos e a armadura ficam fora da lista enquanto equipadas. Arrastar para um espaço equipa; arrastar de volta guarda; transferir uma unidade entre mãos mantém a identidade única. Os callbacks de equipamento são os mesmos de `WorldHands` e do combate existente. As ações especiais e os roteiros de origem continuam acessíveis pelo controle circular, sem acrescentar uma barra de botões ao layout normal.

A transferência usa `loot.frm`, com mochila à esquerda, recipiente à direita, prévia do personagem e imagem original do recipiente. `ObjectPortraitArt` lê o FID mundial na direção do objeto e usa o último frame, como o CE: `arvase1.frm` no pote (23×24), `chest1.frm` no baú aberto (frame 3 de 4). O retrato é centrado sem ampliar o pequeno sprite original. Ambas as listas têm sprites, quantidades e rolagem/setas originais. O botão TAKE ALL usa `invmaup/invmadn` no retângulo CE `(432,204,39,41)`. Quando necessário, o controle circular conserva a aproximação do recipiente. Peso, distância, movimento, portas/scripts e permissões continuam sendo avaliados pelo domínio.

Soltar uma pilha abre `movemult.frm`, com imagem, contador, mais/menos, ALL, DONE e CANCEL. O contador compõe os dígitos aprovados `USE_THIS`; os contadores de HUD/SPECIAL/Skilldex permanecem intactos. Cancelar, soltar fora de um destino válido ou fechar a janela não transfere nada. Tokens por janela/atualização impedem que um arrasto ou confirmação antiga alcance uma tela reaberta. O encerramento cancela o drag nativo explicitamente.

A chapa 2.5D da HUD foi preservada; o sprite original do item da mão ativa é desenhado sobre ela, com modo de ataque, custo em AP e indicação curta da mão. O ícone acompanha equipamento, troca de mão e perda/arremesso do item.

## Armazenamento e persistência

O domínio anterior só permitia devolver um item ao dono original. `WorldContainerStorage` acrescenta depósito em recipiente comum acessível, inclusive para a lança inicial e itens vindos de outros mapas, sem alterar MAP/PRO ou inventar outro objeto. `StoredItem` fica no ledger da **origem**, com destino e quantidade. As unidades saem de `CarriedQuantity`, liberam as mãos quando necessário e deixam de pesar na mochila; retirá-las preserva mapa, dono e chave originais.

`ContainerContents` reúne itens nativos e armazenados com mapa de origem explícito e uma chave de transferência distinta. TAKE ALL valida o peso e todas as permissões antes de alterar o conjunto. `ReturnItem` mantém seu contrato de devolução à origem. O baú do desafio conserva sua custódia específica, sem ser reutilizado como armazenamento geral.

O checkpoint permanece v14. `SavedArea.Stored` é uma extensão opcional, omitida quando vazia; saves anteriores continuam carregando. A restauração valida destinos reais, identidades, tuplas únicas e a soma de todas as alocações (uso, consumo, custódia, chão e armazenamento). Uma lança inicial depositada permanece contabilizada no kit, sem nova concessão. `GroundSource` passa a resolver também a identidade sintética do kit para permitir sua coleta depois de um arremesso.

Armas carregadas preservam a carga. Em uma pilha de munição parcialmente usada, as caixas cheias podem ser depositadas mantendo a caixa parcial na mochila; depositar a última caixa parcial em outro recipiente é recusado. A devolução à origem continua usando a regra preexistente de combinação dos cartuchos. Recipientes com scripts não homologados e depósitos em corpos continuam sujeitos aos limites existentes; não se afirma suporte a qualquer script de contêiner.

## Assets e validação

Quatro FRMs adicionais foram selecionados explicitamente do `master.dat`, lido sem modificação: `invmaup`, `invmadn`, `allbon`, `allboff`. [Plano e hashes](../ui/inventory/asset-plan.json); metadados completos em `ui/classic/manifest.json` e no catálogo agregado. A biblioteca passa a **244 FRMs / 291 PNGs**. As molduras, setas e fundo de quantidade já estavam convertidos. Os ícones de itens são resolvidos pelo FID/PRO/FRM existentes; as texturas conservam `inventory_fid`, `source_resource`, `source_hash`, `palette_hash` e `upscale_key` para identificação futura.

- Baseline: 571 grupos em `.local/inventory-drag-before.log`. Armazenamento: **579 grupos** em `.local/inventory-storage-tests.log`, incluindo depósito da lança, divisão de pilha, outro mapa, recusa/stale, save adulterado/sobreposição, TAKE ALL atômico, munição/arma carregada e coleta da lança sintética. O leitor de retrato acrescenta mais dois grupos para último frame/paleta/transparência e dados corrompidos.
- O teste `--inventory-drag-test` usa eventos reais de pressionar/mover/soltar no viewport, com transformação correta das janelas embutidas; não usa `ForceDrag` para simular sucesso. A pilha de três unidades do teste da quantidade é uma fixture de UI separada, sem alterar as quantidades dos MAPs originais.
- `.local/inventory-final-InventoryDrag.json` e `inventory-final-1280.json`: gesto de mouse, equipamento, transferência, cancelamento, quantidade e save/load aprovados em 1440×900 e 1280×720, em desktop isolado. `.local/inventory-drag-headless.log`: mesmo cenário aprovado sem janela.
- `.local/inventory-final-InterfaceAssets.json`, `inventory-final-ModularHud.json` e `inventory-final-Fo4Actors.json`: regressões completas de interfaces, callbacks/progressão, AP/hatch e combate/lança aprovadas. A biblioteca de 244 FRMs/291 PNGs e os hashes dos PNGs `USE_THIS` foram verificados pela Godot.
- `.local/inventory-drag-after.log`: 581 grupos na verificação final; `.local/inventory-drag-build.log`: build sem avisos/erros. A última captura direcionada inclui a verificação explícita do botão TAKE ALL em 39×41 pontos e do retrato verdadeiro do pote/último frame do baú.
- Prévia de roupa usa o modelo FO4 aprovado; esta tarefa não acrescenta troca de malha de roupa por armadura nem modifica modelos 3D de recipientes.

Correção do enquadramento de ícones longos: TextureRect passa a ignorar o mínimo da textura antes de recebê-la e acompanha os limites da linha, incluindo a redução da área útil pela rolagem. A lança (159×39) antes mantinha largura 159 dentro da coluna de 64 e era cortada; agora é ajustada inteira com a proporção preservada. A regressão geométrica reproduziu o erro antes da mudança e passou com o cenário de drag/drop em .local/spear-icon-fixed.json. Nenhum sprite original foi modificado.

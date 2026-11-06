# CONT-007: entrega dos itens da Anciã

Implementação entregue sem commit pela worktree `D:\Dev\FalloutRemakeCodex`, branch `agent/codex-work`, sobre `b6d9ee3`. A combinação com COV/Claude sobre `406e196`, suas revisões e a promoção à main constam em [integration-cont-007-2026-11-06.md](integration-cont-007-2026-11-06.md). As evidências abaixo são da origem; não houve push.

## Comportamento implementado

Ao confirmar uma rota auditada que aceita a missão (`Node015`), `WorldSession` entrega **152 Caps PID 41** e **1 cantil de Vic PID 267**, antes de gravar os efeitos da conversa. Peso desconhecido ou excesso de capacidade recusam o conjunto inteiro. Lembretes e repetição de confirmação não concedem novamente.

As Caps preservam o objeto original da Anciã: offset `126820` no Vanilla, `232940` no RPU. O cantil é uma instância criada explicitamente pelo diálogo, com chave `grant:elder:...`, ID/offset `-1` e tamanho binário zero; não simula um registro original. Nenhum MAP, PRO, INT, MSG ou arquivo da instalação foi alterado.

`ItemGrants.cs` registra as concessões no inventário da área. Elas participam da carga e do depósito/restituição do baú existente, com devolução ao NPC bloqueada. O recibo específico persiste separadamente de `SavedArea.Taken`, evitando dupla declaração como saque de cadáver. `WorldElderInventory.cs` valida a origem, efetiva a entrega e reconstrói o inventário no carregamento.

## Persistência e interface

Novos saves usam **v14 / neutral-v14**, com campo explícito `ElderInventory`. Saves v1–v13 continuam aceitos conforme seus contratos. Recompensas apenas projetadas em saves v10–v13 tornam-se **pendentes**, sem inventar itens no carregamento: perto da Anciã, o botão **Receber itens pendentes** permite a entrega única com verificação de peso e dos dados de origem.

O cantil usa seu PRO para peso, texto e arte da bolsa mesmo quando o mapa não contém esse protótipo como dependência. O perfil RPU é determinado pela área de Arroyo, preservando a captura/restauração quando o mapa ativo é outro.

## Evidências e limites

- Suíte anterior: **494 grupos**; suíte atual: **505 grupos sintéticos aprovados**. Inclui migração v10–v13, concessão no primeiro diálogo e na conversa repetida, capacidade exata/sobrepeso sem efeitos parciais, adulteração de recibo, retorno bloqueado e save/reload RPU fora de Arroyo.
- Compilação Godot C#: zero erros e avisos.
- Vanilla: **23/23 etapas aprovadas**, com `ARROYO_ELDER_INVENTORY_OK`. Manifesto local: `D:\Dev\FalloutRemakeCodex\.local\temple-validation-20261105-232823-447d4586\manifest.json`.
- RPU: **23/23 etapas aprovadas**, com `ARROYO_ELDER_INVENTORY_OK`. Manifesto local: `D:\Dev\FalloutRemakeCodex\.local\temple-validation-20261105-233254-d7fc74fa\manifest.json`.
- A verificação headless adicional exige `ARROYO_ELDER_INVENTORY_OK`: entrega real à bolsa da sessão, texto/arte do cantil, peso, save/load v14, retirada legada e rejeição de callback encerrado.

Esta entrega integra o protótipo de consulta à `WorldSession`; não executa todos os scripts de missão nem transforma a consulta inteira em diálogo final de gameplay. O baú foi exercitado diretamente em `ItemTransferSession`; o novo caso não simula uma campanha completa com concessão seguida de duelo e checkpoint de custódia. Headless não comprova fidelidade gráfica.

O código recebeu revisão independente sem bloqueantes. A primeira validação completa Vanilla foi seguida apenas por ajustes de mensagens e pela inclusão do marcador na lista de evidências exigidas; a validação RPU e sua suíte sintética executaram sobre essa revisão final. O manifesto de transferência, com base, lista explícita de arquivos e hashes, está em `.local/cont-007-manifest.json`.

Nature e o kit modular antigo, ausentes nesta worktree, usam junctions para os assets existentes da principal; os caches necessários foram disponibilizados localmente. Não houve regeneração de GLB/imports nem inclusão de assets no Git. A tentativa inicial com Nature ausente foi rejeitada, e a validação reiniciada após disponibilizar as dependências.

# Criaturas armadas pelo inventário do MAP

06/11/2026 · worktree `D:\Dev\FalloutRemakeClaude`, branch `agent/claude-work`. Continua `ai-firearms-2026-11-04.md`.

## O que o original faz (código do CE, revisão e97087b)

- **Arma da criatura (`critterGetItem2`):** a criatura ataca com o primeiro item do inventário marcado com `OBJECT_IN_RIGHT_HAND` (0x02000000).
- **Recarga da IA (`_ai_try_attack` + `weaponReload`):** tira balas só da caixa de cima da pilha (`ammoGetQuantity`).
  - **Caixa de cima vazia:** é destruída (`_obj_destroy` → `itemRemove(..., 1)`), e as caixas de baixo continuam cheias (`itemRemove` copia o objeto com a caixa cheia).
- **Saque de corpo (`inventoryOpenLooting`):** só o roubo esconde os itens equipados, então o saque de um corpo mostra a arma da mão.

## O que mudou

- **`WorldFirearms`:**
  - **`CritterArms`:** monta a arma da mão direita com a carga do mundo ou do MAP, o outro modo e a munição carregada, na ordem do inventário. A criatura fica com o golpe próprio quando:
    - não segura nada;
    - a arma é lança-chamas;
    - a arma é de arremesso, porque onde ela cai não é modelado;
    - é uma pilha de armas com uma carga só;
    - a carga é ilegível.
  - **Ao aplicar a luta:**
    - a arma da criatura, na mão ou guardada, fica com as balas finais;
    - as balas tiradas da pilha dela viram déficit do lado do dono.
  - **Déficit do lado do dono:** agora pode somar mais de uma caixa. Ao pegar a pilha, as caixas esvaziadas vêm primeiro e somem; ao devolver, elas são absorvidas.
  - **Checkpoint:** aceita esse déficit até as caixas restantes. Não há campo novo no v13.
- **`CombatAi`:** a criatura que guarda a arma sem munição a registra em `CombatantState.PutAway`, com a carga.
- **`CombatSession.AiReload`:** passa a tirar balas só da caixa de cima, como o CE. A versão de 04/11 tirava balas da pilha inteira.
- **`WorldCombat.BeginCombat`:**
  - **Armas:** dá às criaturas a arma, o golpe próprio e a munição.
  - **Recusa:** se a munição de uma criatura sumiu, a luta não é aplicada.
- **`WorldSession.TakeItem`/`TakeAllItems`:** passam a quantidade pega para `AmmoTaken`. São duas linhas, fora das partes que o Codex está mexendo.

## Limitações

- **Nos mapas jogáveis:** só formigas e radscorpions entram em lutas no mundo (`WorldCombat.EncounterPids`). Nenhum item de arma de fogo existe nos mapas 3, 4 e 126, e a auditoria do Templo não mudou, então tudo isso só aparece nos testes sintéticos. Cameron luta o duelo sem armas, por outro caminho (`WorldTempleDuel`).
- **Arma na mão de um corpo:**
  - **No CE:** o jogador pode pegá-la.
  - **Aqui:** o roteamento de itens recusa itens equipados (`ItemTransferSession.Eligibility`, flags 0x07000001), e esse contrato é consolidado. Mudar isso fica para um pedido explícito.
  - **Carga:** a arma fica no corpo com a carga guardada.
- **Caixas esvaziadas no saque:** até alguém pegar a pilha, a janela de saque ainda conta as caixas que a criatura esvaziou. As balas estão certas; só o número de caixas mostrado fica a mais.
- **Fora do modelo:**
  - a criatura não procura outra arma no inventário nem no chão;
  - a peculiaridade do `aiHaveAmmo` que guarda a arma quando acha munição de outro calibre não foi reproduzida;
  - a criatura não arremessa.

## Validação

- **Testes:** 498 grupos.
  - **Novos em `WorldCritterArmsTests`, 4 grupos:**
    - **Arma da mão:** pistola vazia e 34 balas, uma caixa de cima de 10 sobre uma cheia de 24. Sem nada na mão, o golpe natural continua como antes.
    - **Recusas:** item carregado sem a marca de mão, pilha de duas pistolas, carga ilegível. A lança é usada de ponta.
    - **Luta aplicada:**
      - a formiga recarrega 10 da caixa de cima e morre;
      - o checkpoint guarda a carga e uma caixa inteira de déficit;
      - no mundo e no restaurado, a primeira caixa pega é a vazia e some, a segunda vem com 24 balas, e a pistola continua no corpo com a carga.
    - **Luta descartada:** nada muda.
  - **Atualizado em `AiFirearmTests`:** a recarga de uma pilha de 30 tira 6, a caixa de cima, e a arma guardada mantém a carga.
- **Auditoria do Templo (`--temple-run-report`):** os números não mudaram (Escolhido 16/2, Narg 19/18, Mingan 18/19, Chitsa 20/20).
- **`Validate-Temple.ps1`:** 23 passos aprovados (`.local/temple-validation-20261106-165956-a6515b99`).

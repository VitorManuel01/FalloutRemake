# IA com armas de fogo

04/11/2026 · worktree `D:\Dev\FalloutRemakeClaude`, branch `agent/claude-work`. Continua `firearms-2026-11-02.md` e
`firearms-world-2026-11-02.md`.

## O que o original faz (código do CE `combat_ai.cc`/`combat.cc`, revisão e97087b)

- **Escolha do modo (`_ai_pick_hit_mode`):** o segundo modo (rajada) depende de `area_attack_mode`:
  - `always`: sempre.
  - `sometimes`: 1 em `secondary_freq`.
  - `be_sure`, `be_careful` e `be_absolutely_sure`: com 85, 50 e 95 de acerto no tronco, e só se a rajada for segura.
  - **Sem a chave:** 1 em `secondary_freq`, se IN < 6 ou o alvo está a menos de 10 hexes.
  - **Depois disso:** `best_weapon` precisa aceitar o tipo (`_weapPrefOrderings`), o alcance precisa chegar e os AP precisam pagar.
- **Uso da arma (`_ai_can_use_weapon`):**
  - **Braços:** nenhum aleijado com arma de duas mãos; os dois aleijados impedem qualquer arma.
  - **Perícia:** pelo menos `min_to_hit`.
  - **Preferência:** `best_weapon` precisa aceitar o tipo do modo primário.
- **Segurança da rajada (`_combat_safety_invalidate_weapon`):** simula a rajada (gasta sorteios). É insegura se atingir um companheiro vivo, que não seja o alvo, com DR × (dano máximo − DT) / 100 > 0. Por esse teste do CE, um companheiro sem DR não conta.
- **Tentativa de ataque (`_ai_try_attack`):**
  - **Rajada insegura:** troca de arma (`_ai_switch_weapons`). Como a arma na mão é a melhor carregada, o modo é sorteado de novo.
  - **Sem munição:** recarrega da primeira pilha que serve (`aiHaveAmmo` + `weaponReload`, uma pilha só). Paga o AP da recarga, ou o que restar (correção do sfall). Sem munição, guarda a arma (`_inven_unwield`) e fica com o golpe próprio.
  - **AP insuficiente ou braço aleijado:** troca de arma. Sem outra arma, usa o golpe próprio se puder pagar, sem soltar a arma.
  - **Linha de tiro bloqueada:** aproxima-se (`_ai_move_steps_closer`).

## O que mudou

- **`CombatantState`:**
  - **`SecondMode`:** o outro modo da arma na mão.
  - **`NaturalWeapon`:** o golpe próprio da criatura.
- **`CombatSession`:**
  - **`Spray`:** a rajada separada da aplicação do dano, usada pelo ataque e pela simulação.
  - **`BurstEndangersFriends`:** o teste de segurança da rajada.
  - **`AiReload`:** a recarga da IA, de uma pilha só, com AP pago até zerar.
- **`CombatAi`:**
  - **Preferências:** `Prefers` (`_caiHasWeapPrefType`).
  - **Escolha de modo:** `PickHitMode`, com o novo sorteio quando a rajada é insegura.
  - **Sem munição:** recarga, ou guarda a arma.
  - **AP insuficiente ou braço aleijado:** golpe próprio no turno. A arma volta à mão no fim do turno (`Rearm`).
  - **AimBlocked:** antes encerrava a tentativa; agora a criatura se aproxima, como no CE. Para armas naturais de alcance 1 isso nunca acontece.

## Diferenças e limitações

- **Segundo modo de arremesso:** a IA não o escolhe. O CE o escolhe com uma arma reserva ou numa rolagem de IN.
- **Inventário:** a criatura não procura outra arma na bolsa (`_ai_search_inven_weap`) nem no chão (`_ai_search_environ`).
- **Animação:** a checagem de que existe animação para a arma (`artExists`) não existe aqui.
- **Explosivos:** o raio de dano não é modelado.
- **Mundo:** as criaturas dos mapas ainda entram na luta só com o golpe natural. Nenhuma criatura dos mapas 3, 4 e 126 carrega arma de fogo, então armá-las a partir do inventário do MAP fica para quando houver mapas com atiradores. Por isso esta IA só é exercitada pelos testes sintéticos.

## Validação

- **Testes:** 486 grupos, 5 novos em `AiFirearmTests`:
  - **Preferências:** a tabela de `best_weapon`.
  - **`always`:** rajada de 10 de 30 balas.
  - **`be_careful`:**
    - um companheiro com DR na linha força o tiro simples;
    - um sem DR não conta, e a rajada o atinge.
  - **Arma vazia:** recarrega 30 por 2 AP e atira. Sem munição, guarda a arma e avança com o golpe próprio.
  - **AP insuficiente:** dá um soco de 3 AP em vez do tiro de 5 AP, e a SMG volta à mão.
- **Auditoria do Templo:** os números não mudaram (Neutro 16/2, Narg 19/18, Mingan 18/19, Chitsa 20/20).
- **`Validate-Temple.ps1`:** 23 passos aprovados. A prévia não mudou, então não houve captura.

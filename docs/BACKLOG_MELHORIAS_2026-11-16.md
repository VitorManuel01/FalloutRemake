# Backlog de Melhorias e Evolução do Gameplay — FalloutRemake

> **Data do Registro:** 16/11/2026  
> **Tipo de Documento:** Planejamento futuro e backlog de requisitos (nenhuma implementação aplicada nesta etapa)  
> **Base de Referência:** Consolidação `main` / `origin/main` após `f38a7f2` e suíte de [PROJECT_STATUS.md](PROJECT_STATUS.md)

---

## 1. Diretriz Arquitetural Central (Desacoplamento Combate × Estado × Apresentação)

> **Princípio obrigatório (itens 2, 3, 5, 17, 18 e 29 — extensível a 8, 25, 26, 27 e 31):**

O cálculo de estado lógico do combate e dos personagens **não deve depender nem ficar bloqueado aguardando o término visual das animações**:

1. **Separação estrita em três camadas:**
   - **Lógica de Combate (`CombatSession` / regras):** calcula imediatamente acertos, dano, efeitos críticos, remoção de HP, retirada de combatente morto/inconsciente/fugitivo da lista ativa e condição de término de combate.
   - **Estado dos Personagens e do Mundo (`WorldSession`):** registra posição autoritativa, armas empunhadas, condições, cadáveres, inventário e tempo de jogo sem aguardar tweens visuais.
   - **Apresentação Visual e Áudio (`Preview`):** consome eventos enfileirados/emitidos pela lógica e reproduz de forma contínua e natural as animações (saque de arma, estocada, reação física, múltiplos tipos de morte, projéteis e sons sincronizados).
2. **Transição *seamless* de saída do combate:** quando o último inimigo recebe dano fatal (ou o combate termina), ele sai imediatamente da lista de combatentes vivos no estado lógico enquanto a sua animação de morte termina de tocar normalmente na cena — sem travadinhas de milissegundos, sem congelar o modo de turno e sem teletransportar ou reproduzir caminhadas fantasmas do jogador após sair do combate.

---

## 2. Agrupamento por Blocos de Trabalho (Visão de Planejamento)

| Bloco | Tema | Itens Incluídos | Foco Principal |
| :--- | :--- | :--- | :--- |
| **Bloco A** | **Combate Desacoplado, Animações & Áudio** | **#2, #3, #5, #17, #18, #25, #26, #29, #31** | Saque animado ao iniciar combate, morte imediata no estado lógico com animação contínua/variada (formigas e humanos), zero caminhada residual pós-combate, variação de ataques, reações físicas (dano/esquiva/bloqueio), fim de combate inteligente, sincronia exata animação↔dano↔som e opções de velocidade (clássico/moderno). |
| **Bloco B** | **Movimentação, Travessia, Sneak & Destaque** | **#1, #13, #14, #15, #22, #33** | Cancelar/redirecionar caminhada e corrida em andamento ao clicar em outro hex, saída natural de Cameron desviando do jogador, troca automática de área ao pisar na saída (sem `Enter`), entrada limpa na 2ª área sem andar de fora do mapa, animação furtiva + ativação pelo Skilldex e destaque diferenciado para objetivos interativos. |
| **Bloco C** | **Lança 3D, Cobertura Visual & IA Tática** | **#8, #21, #27, #28** | Lança 3D em voo no arremesso com colisão por tipo de parede (fincar em metal fino vs. ricochetear/parar em parede grossa), recuperação refletida no inventário, indicador azul de cobertura + animação de agachar/espiar-atirar e IA tática natural sem vantagens artificiais. |
| **Bloco D** | **Mundo Vivo & Reforços em Combate** | **#19** | Avanço proporcional de tempo durante ações/turnos de combate para rotinas de NPCs/criaturas fora da luta, permitindo entrada dinâmica na iniciativa quando perceberem hostilidade. |
| **Bloco E** | **HUD, Interface Clássica, Pip-Boy & Log** | **#6, #7, #10, #11, #12, #20, #23, #24** | Bloqueio do Pip-Boy até entrega em Arroyo, remoção de textos flutuantes sobre contêineres, botões melhores de +/- skill, destaque visual em condições e atributos clicáveis no `CHAR`, barra de iniciativa interativa (retratos, pulso, condições, câmera, previsão de rodada), feedback visual de chance/VATS e log de combate expansível com detalhes de rolagem. |
| **Bloco F** | **Persistência Completa, Áudio & QA/Debug** | **#4, #9, #16, #30, #32** | Correção do áudio estourado/robótico do Cameron, múltiplos slots de save + quick save + nome editável, persistência integral do estado do mundo sem reexecutar eventos concluídos, modo debug/cheat de teste rápido e suíte automatizada de cenários end-to-end. |

---

## 3. Registro Completo dos Requisitos (`#1` a `#33`)

### Bloco A — Combate Desacoplado, Animações, Fim de Turno e Áudio Sincronizado

- **[ ] #2 — Animação de sacar arma ao entrar em combate e manter postura armada:**  
  Ao entrar em combate desarmado mas possuindo a arma selecionada (ex.: lança), reproduzir a animação de saque correspondente e transicionar o modelo e os ataques subsequentes para o modo armado, em vez de permanecer visualmente em animação desarmada.
- **[ ] #3 — Encerramento imediato do modo de turno na morte do último inimigo + animação de morte:**  
  Corrigir o bug em que o jogador permanece preso no modo de turno após matar a única/última criatura do combate, garantindo simultaneamente que a animação de morte da criatura seja reproduzida.
- **[ ] #5 — Eliminar caminhada fantasma pós-combate:**  
  Quando o jogador se movimenta durante o combate e sai dele, o personagem deve permanecer parado na posição final já alcançada no combate, sem reproduzir uma caminhada/interpolação retroativa até lá ao retornar para a exploração.
- **[ ] #17 — Variar animações de ataque dos inimigos:**  
  Sortear/alternar entre todas as animações compatíveis disponíveis para o mesmo tipo de ataque dos inimigos, evitando repetição idêntica contínua.
- **[ ] #18 — Morte natural, sem travamento e com variação contextual:**  
  Eliminar a travada de milissegundos antes de aplicar a pose de morte (incluindo melhora visual da morte da formiga), reproduzindo animações completas e fluidas com seleção compatível pelo motivo/tipo da morte (e variações dentro do mesmo motivo), em transição *seamless* com o fim do combate.
- **[ ] #25 — Reações físicas aos ataques, esquivas e bloqueios:**  
  Inimigos (e atores, quando houver clipes) devem reagir fisicamente a impactos conforme direção, intensidade, região atingida e tipo de ataque, além de reproduzir animações de esquiva e bloqueio compatíveis.
- **[ ] #26 — Sistema de sons no jogo e sincronização animação ↔ dano ↔ som:**  
  Integrar efeitos sonoros de combate e ações com sincronismo preciso de frame/evento: dano de golpe de lança, tiros, projéteis e impactos só são aplicados visual/sonoramente no instante exato do contato na animação (mantendo a consistência lógica sem bloquear a máquina de estados).
- **[ ] #29 — Fim de combate inteligente:**  
  Encerrar o combate considerando não apenas morte, mas também fuga completa, inconsciência ou ausência de ameaça ativa conforme regras do CE — sem encerrar prematuramente caso novos combatentes possam ingressar na luta por percepção/proximidade.
- **[ ] #31 — Opções de velocidade e apresentação de combate (Clássico vs. Moderno):**  
  Permitir ajustar velocidade de animações, movimento de câmera e duração das transições (presets Clássico e Moderno) sem alterar nenhum cálculo ou regra numérica de combate.

### Bloco B — Movimentação, Travessia, Sneak e Interação no Mundo

- **[ ] #1 — Redirecionamento imediato de rota em exploração (incluindo corrida):**  
  Clicar em outro hexágono enquanto o personagem já está andando ou correndo em exploração deve cancelar suavemente o trajeto atual (a partir do passo corrente válido) e redirecionar imediatamente para o novo destino, preservando/suportando corrida.
- **[ ] #13 — Saída natural do Cameron com desvio dinâmico:**  
  Reimplementar a saída do Cameron na cena de forma natural: se o jogador estiver bloqueando a passagem, Cameron percebe a obstrução e recalcula/desvia o caminho em vez de travar ou ignorar o ator.
- **[ ] #14 — Transição automática por hexágono de saída (sem tecla `Enter`):**  
  Entrar/sair de áreas diretamente ao pisar no hexágono de transição, eliminando a necessidade de pressionar `Enter` manualmente (mantendo validações de estado/combate).
- **[ ] #15 — Entrada limpa na segunda área do Templo:**  
  Corrigir a entrada da segunda área do Templo para que o personagem já apareça corretamente posicionado no ponto de chegada dentro do mapa, em vez de entrar "andando" de fora dos limites visuais do cenário.
- **[ ] #22 — Finalizar Sneak (animação furtiva + integração no Skilldex):**  
  Adicionar animação dedicada de caminhar/mover-se furtivo enquanto o modo Sneak estiver ativo e conectar o acionamento do modo ao botão de Furtividade no Skilldex da HUD 2.5D.
- **[ ] #33 — Destaque de objetivos interativos separado do loot:**  
  Diferenciar visualmente (ex.: via destaque contextual / Alt) objetos relevantes de exploração — portas, interruptores, armadilhas **já percebidas** e passagens — do destaque de loot, sem jamais revelar armadilhas ou segredos ainda não descobertos.

### Bloco C — Armas Arremessadas 3D, Cobertura Visual e IA Tática

- **[ ] #8 — Modelo 3D da lança em trajetória no arremesso:**  
  Exibir o modelo 3D da lança percorrendo visualmente a trajetória aérea até o alvo durante o arremesso.
- **[ ] #21 — Finalizar cobertura com indicador azul e animações táticas:**  
  Concluir o sistema de cobertura com indicação visual clara (escudo ou meio escudo azul na barreira usada para proteção) e animações modernas isométricas de combate com armas de fogo (agachar em meia cobertura, encostar de costas em parede alta, inclinar/sair para mirar e atirar).
- **[ ] #27 — Física, colisão e recuperação de armas arremessadas:**  
  Complementando o item `#8`: a lança sai da mão, percorre o trajeto, acerta ou erra e termina em posição coerente no cenário respeitando obstáculos e **tipo de parede** (ex.: fincar em parede de metal fina vs. parar/cair diante de parede grossa de pedra), podendo ser recuperada no cenário (sem chance de quebrar), com atualização consistente no inventário.
- **[ ] #28 — IA de combate mais natural:**  
  Inimigos devem buscar rotas válidas, evitar bloqueios entre aliados, avaliar/usar cobertura e reposicionar-se taticamente respeitando rigorosamente custos de AP e regras do combate, sem receber vantagens artificiais.

### Bloco D — Mundo Vivo e Entrada Dinâmica em Combate

- **[ ] #19 — Mundo vivo durante o combate e entrada contínua de novos inimigos:**  
  O mundo não deve congelar durante o combate: simular passagem proporcional de tempo por ações/turnos para que NPCs e criaturas fora da luta continuem suas rotinas; ao perceberem hostilidade e satisfazerem critérios de entrada, devem ser inseridos dinamicamente na barra de iniciativa do combate ativo.

### Bloco E — HUD, Interface Clássica, Ficha CHAR, Pip-Boy, Log e VATS

- **[ ] #6 — Bloqueio de progressão do Pip-Boy até o prólogo de Arroyo:**  
  Manter o Pip-Boy indisponível no início do jogo até o momento narrativo/de progressão em que o Chosen One o recebe após vencer/passar pelo Cameron e sair para Arroyo.
- **[ ] #7 — Remover texto flutuante acima dos contêineres:**  
  Retirar os rótulos de texto flutuantes acima dos contêineres no cenário (`ITENS · N` / `VAZIO`), mantendo a identificação limpa pelo inspetor/interação/cursor.
- **[ ] #10 — Botões melhores para aumentar/diminuir skills:**  
  Aprimorar usabilidade, área de clique e resposta visual dos controles `+` / `-` de alocação de pontos de perícia.
- **[ ] #11 — Destaque visual nas condições clicadas no menu CHAR:**  
  Ao clicar em uma condição na ficha `CHAR`, realçar levemente a cor da tipografia para feedback claro de seleção ativa.
- **[ ] #12 — Destaque visual nos atributos clicados no menu CHAR:**  
  Ao clicar em atributos secundários na ficha `CHAR` (*Armor Class*, *Action Points*, *Carry Weight*, etc.), alterar ligeiramente a cor do texto para indicar o item selecionado.
- **[ ] #20 — HUD de barra de iniciativa completa:**  
  Implementar barra/faixa de iniciativa com:
  - retratos/ícones dos combatentes na ordem de turno;
  - contorno pulsante no combatente ativo;
  - ícones de condições (*envenenado*, *cego*, *membro incapacitado*, *caído*, etc.);
  - clique no retrato para centralizar a câmera no respectivo combatente;
  - previsão visual da próxima rodada quando houver mudança de ordem ou entrada de novos participantes.
- **[ ] #23 — Feedback visual da chance de acerto / VATS:**  
  Aprimorar a leitura visual em cena/mira para chance de acerto e seleção de partes do corpo (estilo VATS / aimed shot).
- **[ ] #24 — Log de combate expandido:**  
  Manter por padrão as mensagens curtas clássicas no visor CRT/log e oferecer expansão opcional para inspecionar detalhadamente dano bruto/final, críticos, resistências (`DT`/`DR`), motivos de erro e resultados das rolagens.

### Bloco F — Áudio de Cameron, Persistência Completa, Debug/Cheat e Testes E2E

- **[ ] #4 — Corrigir áudio do Cameron (distorcido/robótico):**  
  Investigar e corrigir a decodificação/taxa/formato do áudio de voz do Cameron (ACM / reprodução no Godot), eliminando o som estourado e robotizado.
- **[ ] #9 — Múltiplos save slots, Quick Save e nome editável no save manual:**  
  Substituir o slot único por múltiplos slots de salvamento, atalho de *Quick Save* e campo pré-preenchido com edição de nome antes de confirmar o save manual.
- **[ ] #30 — Persistência completa do estado do mundo:**  
  Complementando o `#9`: garantir que os save-slots persistam integralmente posições, inventários, equipamentos, estados de NPCs, cadáveres, portas, explosivos/armadilhas, scripts e progresso do mapa, retomando sem recriar eventos ou ações já concluídas.
- **[ ] #16 — Modo Debug / Cheat para agilizar testes:**  
  Adicionar painel/comandos explícitos de desenvolvimento isolados do gameplay normal (ex.: *one-hit kill*, *god mode*, matar todos os hostis da área, conceder itens no inventário e atalhos correlatos) para acelerar testes manuais.
- **[ ] #32 — Suíte automatizada de cenários end-to-end:**  
  Construir testes reproduzíveis (com relatório detalhado de falhas) cobrindo cenários integrados completos: combater formigas, derrotar Cameron, bloquear a passagem de saída do Cameron, atravessar áreas, salvar/carregar múltiplos slots e arremessar armas com colisão/recuperação.

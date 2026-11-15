# Narg, Cameron e lança inicial no mundo

Integração em `D:\Dev\FalloutRemakeCodex`, preservando a HUD 2.5D e a seleção/criação existentes. Fontes do Claude: `05aea67` (humanos FO4 no Templo), `5264944` (lança nas duas mãos e sacar/guardar) e `f323f2d` (inventário inicial). A frente de Sneak da worktree Claude não faz parte desta integração.

## Modelos e animações

`CreatureModels` instancia `Assets/Characters/Narg.glb` para o jogador e `Cameron.glb` para Cameron, PID `0x01000112`. São as exportações aprovadas do pipeline Fallout 4, copiadas sem conversão. Ambos têm esqueleto de 144 ossos, anexos `Spear_hand`, `Spear_hand_L`, `Spear_back`, `Spear_back_L` e clips de idle, caminhada e ataque com lança para cada mão.

`UpdateHandedSpear` acompanha a mão ativa e mantém os clips de sacar/guardar até o fim. Os arquivos `.clips.json` comandam a transferência costas/mão em `AttachHand` (0,3333 s) e `AttachBack` (0,7667 s). A seleção de mão e o dano continuam nos sistemas existentes; a apresentação não cria outro combate.

Cada GLB e arquivo de eventos tem fonte, destino, tamanho, SHA-256 e uso em [world-models.json](../ui/characters/world-models.json). Os modelos continuam locais, ignorados pelo Git. A instalação clássica e a worktree Claude permanecem intactas. Os modelos anteriores da Codex foram preservados em `.local/fo4-world-before/`.

Para reproduzir o preparo a partir da biblioteca externa:

```powershell
./tools/Stage-Fo4WorldModels.ps1
# Em seguida, importe pelo Godot --headless --editor --path . --import
```

O script verifica todas as fontes antes de copiar, preserva uma cópia de qualquer destino diferente em `.local/fo4-model-backups/` e não copia `.import` de outra worktree. A importação Godot é local. A ficha continua com seu viewport separado e a prévia grande somente por clique na miniatura.

## Inventário inicial

`WorldStartingInventory` reproduz a concessão `Initial_Inven` de `artemple.int`: uma lança PID 7 na mochila, sem equipar. Como a partida do remake inicia diretamente em `arcaves.map` (mapa 3), o kit é instalado nesse ponto para todos os perfis. Não depende de qual personagem foi escolhido.

O kit tem identidade própria `start:3:artemple-initial-inven`, sem posição, ID ou offset de objeto original; não aparece como recipiente e não recebe devoluções. A lança segue as rotas existentes de equipamento, arremesso e itens. A representação usa `TakenItem` e mantém checkpoint v14. Saves anteriores sem a linha do kit recebem uma unidade; uma linha já consumida/arremessada impede nova concessão. Reiniciar a partida recria o inventário inicial.

`CollectedItems`, `CollectedCount` e `CollectedWeight` separam as coletas do mundo do kit para as verificações existentes. A mochila continua incluindo a lança e seu peso real.

## Evidências e limites

- `.local/fo4-domain-final.log`: **571 grupos sintéticos aprovados**, incluindo quatro grupos novos para concessão, identidade/rotas recusadas, v14/reset/saves anteriores e arremesso sem duplicação. Baseline: 567 grupos em `.local/fo4-integration-before.log`.
- `.local/fo4-integration-build-final.log`: build .NET sem avisos ou erros.
- `.local/fo4-actors-headless-final.log`: aprovado com os dez marcadores e sem erros do motor. Modelos reais e lança inicial conferidos em Narg, Mingan, Chitsa, personagem criado e neutro. Clips de sacar, idle, ataque e guardar nas duas mãos; checks existentes de combate, mochila, arremesso/coleta e save/load também aprovados. O enquadramento de hover é igual com e sem captura.
- `.local/fo4-interface-regression.json`: regressão completa das interfaces, callbacks de inventário, criação, progressão e continuidade do Templo/Arroyo aprovada em desktop isolado; hashes `USE_THIS` preservados.
- `.local/fo4-final-Fo4Actors.json`: teste gráfico isolado com capturas dos dois atores e dos estados de lança. O teste oculta temporariamente apenas o letreiro técnico ENTRADA nas capturas aproximadas.
- `.local/fo4-final-CombatTargets.json`: hover, movimento, contorno atrás da parede original e ausência de HP flutuante aprovados com os modelos novos.
- `.local/fo4-final-ModularHud.json`: botões reais, troca de mão, inventário, AP e hatch de combate aprovados; checkpoint preservado.
- `.local/fo4-gameplay-final.json`: execução gráfica completa dos checks existentes de combate por turnos, vitória/XP/corpo, save/load, saída da luta, mãos, equipar pela mochila por 4 AP, arremesso e coleta. A animação por mão usa a própria lança inicial; os outros checks preservam suas fixtures originais.

A integração alcança os atores da cena de jogo e os sistemas de inventário existentes. O ensaio de animações avança clips de forma controlada; não equivale a certificar uma campanha completa. A integração posterior do [seletor de aparências](character-appearance-selector.md) acrescenta os modelos próprios de Mingan e Chitsa por identidade GCD, sem alterar saves. Perfis criados/neutros continuam com a aparência provisória de Narg; troca visual de roupa por armadura permanece fora desta etapa.

A suíte geral `--preview-test` foi tentada e interrompeu na arquitetura por props locais ausentes (`BonesRibCagePelvis.glb`, `MS09AncientPot.glb`, `gomorrahvase01.glb`), antes do combate: `.local/fo4-preview-final.log`. Esses modelos não fazem parte da transferência solicitada. O teste `--fo4-actors-test` executa os checks existentes de combate, mãos, mochila, arremesso e checkpoint diretamente, sem relaxar as verificações de arquitetura. Para testes headless com animações reais, use `--max-fps 30`, como o runner gráfico. O check de tween espera a conclusão real da animação e o prazo de ocupação, com limite de 240 frames, preservando as verificações de posição final e bloqueio da próxima ação.

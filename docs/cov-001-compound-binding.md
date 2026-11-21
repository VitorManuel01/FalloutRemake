# Vínculo isolado com mapa e fontes ativas

Base `d5bb87c`, continuidade do [contrato de vários volumes](cov-001-compound-contract.md). [WorldCompoundCoverBinding.cs](../src/Runtime/WorldCompoundCoverBinding.cs) consulta a sessão do mundo, mas **não registra cobertura nem instala uma política de combate**. `WorldSession`, `CombatSession`, `HexNavigation`, política legada e checkpoint v14 permanecem sem alterações.

## Identidade e atividade

`Create(world, map, sourceHash, elevation, profile)` exige correspondência com o mapa atual, `MapIndex` do cabeçalho, hash ordinal e elevação do ator. Autentica cada chave contra **raízes** do MAP: objetos em inventários não são fontes colocadas. Chave desconhecida, hex/elevação divergentes, tipos incompatíveis, identidades duplicadas e bloqueadores divergentes causam recusa de integridade.

A navegação é reconstruída internamente a partir de `world.Current.Doors.Navigation`. O chamador não pode fornecer um `HexNavigation` antigo ou de outro mapa. O vínculo compara `Key`, `Id`, `Hex`, tipo FID, porta e multihex com a raiz original. Contextos com `DoorFlagDisagreements != 0` são recusados conservadoramente.

Mantêm-se os filtros estabelecidos:

| Fonte ou estado | Resultado |
| --- | --- |
| Tall, FID cenário/parede (2/3) | Tipo permitido, sujeito ao bloqueador ativo |
| Low | Somente cenário FID 2, sem porta ou multihex |
| Criatura, item ou outro tipo | Recusa de integridade |
| Raiz conhecida oculta/substituída/ausente dos bloqueadores de tiro | Inativa, excluída do perfil capturado |
| `NoBlock` sozinho ou `ShootThru` sozinho | Ainda pode bloquear tiro segundo CE |
| `NoBlock \| ShootThru` | Sem bloqueio de tiro, fonte inativa |
| Porta aberta, mesmo ainda presente em `ShotBlockersAt` | Inativa se ausente em `BlockersAt` |

As contagens `CapturedSourceCount` e `CapturedVolumeCount` descrevem a captura; não são contadores vivos. `InactiveSourceKeys` também é imutável. A filtragem não modifica o perfil fornecido, os objetos ou seus IDs.

## Consulta e invalidação

`IsCurrent(world)` e `TryEvaluate(world,from,target,out result)` verificam a instância proprietária, tokens existentes de sessão/reset, área, mapa/hash/elevação e novos registros de bloqueio. As assinaturas abrangem **todas as fontes declaradas, inclusive inativas**, seus cabeçalhos originais/projetados e bloqueadores de tiro/passagem. Fonte oculta que se torna visível invalida a captura anterior; novo vínculo pode ativá-la.

Mudança nos estados selecionados produz `false` e, na consulta, `CoverResult.None`; é preciso refazer o vínculo. Fontes ativas com cabeçalho projetado divergente do original, exceto `Flags`, ou com subtipo alterado são recusadas. Isso inclui rotação, FID e offsets mesmo quando o resumo `HexBlocker` é igual. O contrato atual não aceita uma pose dinâmica re-medida: falta um carimbo de proveniência para essa medição.

Limites explícitos:

- A comparação é **seletiva e por estado**, não um histórico universal de revisões. Estados novamente idênticos podem voltar a corresponder; reset é invalidado pelo token existente `TempleToken`.
- A captura síncrona pressupõe as projeções atuais determinísticas e execução na thread da sessão; não sincroniza mutações concorrentes.
- GLB/cache/material ou transforms de renderização que não apareçam no cabeçalho não são monitorados. Não há certificação de madeira sólida, autoria dos volumes ou correspondência criptográfica do cache.
- `TryEvaluate` devolve geometria, não autorização de ataque, chance de acerto, movimento ou linha de tiro CE. Alterações de bloqueadores não associados às fontes declaradas não constituem uma revisão global do mapa.

## Evidências e reprodução

[CompoundBindingChecks.cs](../src/Preview/CompoundBindingChecks.cs), chamado somente pela auditoria, vinculou **88 fontes/352 volumes Vanilla** e **138 fontes/552 volumes RPU**, todas ativas nessa captura. Em cada perfil recusou seis propostas: mapa, hash e contexto de elevação estrangeiros, chave desconhecida, hex deslocado e fonte em outra elevação. Checkpoints, preferência e registro legado ficaram iguais.

- **558 grupos antes → 567 depois**: nove grupos novos verificam raízes/inventário, identidade, filtros CE, portas, inconsistência de flags, navegação projetada, sessão/reset/troca de mapa, pose/modelo/offsets, fonte inativa tornando-se ativa e preservação de vazios.
- Build Godot **0 avisos/erros**. **6/6 verificações direcionadas** aprovadas em Vanilla/RPU: auditoria, runtime legado e HUD, stderr vazio. A suíte integral de 26 etapas não foi repetida; sua última execução integral permanece em `39347a6`.
- Revisão independente do código e resultados; sem assets, `.import`, instalação clássica, saves ou preferências do usuário alterados.

Reprodução: `--cover-tall-audit-test`, conforme [ensaio original](cov-001-tall-source-audit.md#reprodução). O novo marcador é `COV_COMPOUND_BINDING_OK`. Relatórios de QA passam ao **Schema 5**, com `TrunkProxyDraft.SegmentedAudit.ActiveSourceBinding`; o conjunto segue `RuntimeEligible=false`, a caixa estreita continua recusada e nenhuma fonte alta é registrada no combate.

Evidências na integração: `.local/cov-binding-targeted-validation.json`, `.local/cov-binding-final-<perfil>-<check>.*.log`, `.local/cov-binding-synthetic-after.log`, `.local/cov-binding-build.log`.

## Ensaio de combate com os troncos medidos

[CompoundCombatChecks.cs](../src/Preview/CompoundCombatChecks.cs) usa o adaptador experimental do `CombatSession` com a navegação do mapa 126 e os quatro volumes medidos por árvore. A varredura conta pares distintos de hexágonos caminháveis, fora das saídas, com alvo adjacente à fonte e origem dentro de uma janela de raio 8 e do alcance da pistola. Os combatentes e a arma existem apenas nas sessões isoladas da auditoria.

| Perfil | Pares | Cobertura total com veto CE | Quina com veto CE | Cobertura total ou quina com linha CE livre |
| --- | ---: | ---: | ---: | ---: |
| Vanilla | 91.746 | 2.626 | 5.564 | 0 |
| RPU | 122.132 | 3.523 | 7.464 | 0 |

As testemunhas exercitam a prévia clássica e a composta. Nos vetos, executar o comando preservou AP, munição e RNG. O ensaio também confirmou árvores que bloqueiam tiro e caminhada pelo CE sem classificação de cobertura composta naquele par. A testemunha Vanilla `15870 → 16068` cruzou triângulos no centro e nas laterais, enquanto os volumes compostos classificaram `None`, o que documenta uma limitação da aproximação.

O comando `--cover-tall-audit-test` exige `COV_COMPOUND_COMBAT_OK` e grava o **Schema 6** em `.local/cov001-tall-audit-<hashMAP12>.json`. As contagens e testemunhas ficam em `TrunkProxyDraft.SegmentedAudit.ActiveSourceBinding.ExperimentalCombat`. A caixa estreita mantém `Rejected / SamplesInconsistent`. Os segmentos continuam `RuntimeEligible=false` e o checkpoint da campanha permanece igual byte a byte.

## Ensaio de quina no Templo

[TempleWallCornerChecks.cs](../src/Preview/TempleWallCornerChecks.cs) procura um par caminhável no piso do Templo, com linha de tiro CE livre. O ensaio usa uma peça de pedra do kit vinculada a uma única parede bloqueadora original do MAP. Confirma a quina nos triângulos da peça já posicionada e verifica que o raio central e o outro raio lateral passam por todas as peças de pedra medidas. O volume da peça serve para testar o adaptador naquele par.

| Perfil | Elevação | Peça | Hex da parede | Origem → alvo | Acerto clássico → quina |
| --- | ---: | --- | ---: | --- | ---: |
| RPU | 1 | Quina `Corner1` | 17110 | 15517 → 17310 | 40% → 5% |
| Vanilla | 0 | Ponta `End1` | 12670 | 12273 → 12870 | 72% → 32% |

Os dois casos aplicaram −40 ao acerto bruto. Na RPU, o limite mínimo de 5% transformou o acerto bruto de 0 em chance de 5%. Em ambos os perfis a prévia coincidiu com o disparo executado, que gastou 5 AP e uma bala. Combatentes e arma foram preparados na auditoria. O checkpoint da campanha foi conferido byte a byte.

`--cover-wall-corner-test` roda em modo headless e grava `.local/cov001-wall-corner-<hashMAP12>.json` com a identidade da raiz, a peça, os raios e o resultado do tiro.

## Varredura de ângulos das paredes

[TempleWallAngleChecks.cs](../src/Preview/TempleWallAngleChecks.cs) compara o volume de cada peça da tabela com seus triângulos. Os pares são caminháveis no piso do Templo, com alvo adjacente à raiz do MAP e atacante dentro da janela de raio 8 e do alcance da pistola. A comparação de cobertura usa os pares com linha de tiro CE livre. Antes de classificar um falso bloqueio ou uma falsa quina, o teste também confere os raios nas outras peças de pedra medidas.

| Perfil | Pares com CE livre | Vetados pelo CE | Quinas confirmadas | Quinas falsas | Bloqueios totais falsos |
| --- | ---: | ---: | ---: | ---: | ---: |
| RPU | 403 | 122 | 13 | 4 | 0 |
| Vanilla | 212 | 312 | 2 | 1 | 0 |

Em `15718 → 17310` na RPU, os três raios ficaram livres e o volume penalizou o tiro de 44% para 5%. Em `13070 → 12671` no Vanilla, o mesmo erro reduziu a chance de 80% para 40%. As sessões de combate do ensaio registraram as duas prévias. Os volumes dessas peças seguem restritos à auditoria.

O relatório registra a direção e os limites da instância medida, úteis quando um objeto do MAP mapeia para mais de uma peça. `AngleSweep` contém as contagens e a primeira testemunha de cada divergência. `VolumeMatchesMesh` descreve o resultado de referência com o volume sozinho.

## Confirmação de quina pelos triângulos

O [adaptador composto](../src/Geometry/CompoundCover.cs) usa o volume como filtro para cada raio. O [ensaio de parede](../src/Preview/TempleWallCornerChecks.cs) confirma o contato usando uma cópia dos triângulos da peça e a transformação capturada. Um raio central que passa livre ainda permite quina quando um dos raios laterais atinge a pedra. Os bloqueadores CE são avaliados pela mesma linha de tiro.

O `CombatSession` confirmou **615 prévias** frente às interseções da malha. As **15 quinas reais** conservaram a penalidade e as **cinco quinas falsas** recuperaram a chance clássica. Os cinco disparos corrigidos foram executados no ensaio, cada um gastando 5 AP e uma bala. A RPU voltou de 5% para 44% na testemunha `15718 → 17310`, e o Vanilla voltou de 40% para 80% em `13070 → 12671`.

O relatório de parede inclui a comparação refinada em `AngleSweep.TriangleConfirmed`. A validação cobre as duas peças medidas pelos caminhos de combate do ensaio. O registro posterior documenta a [ativação das duas peças na campanha](cov-001-world-cover.md#paredes-medidas-na-opção-da-campanha) e o [ensaio de percepção 3D do Schema 4](cov-001-world-cover.md#percepção-3d-nas-paredes-validadas), que acrescenta o marcador `COV_WALL_PERCEPTION_OK` ao validador.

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

## Próximo recorte

Projetar um adaptador experimental de combate em fixtures sintéticas, com opt-in explícito e preservação dos bloqueadores CE e da interface legada. A integração ao jogo e qualquer produtor alto dependerão dessa validação e das limitações de medição; o vínculo atual não os habilita.

# Auditoria do componente principal e segmentos do tronco

Base `7bb0fb5`, continuação da [candidata estreita recusada](cov-001-trunk-proxy-draft.md). Implementação de auditoria em [TrunkSegmentChecks.cs](../src/Preview/TrunkSegmentChecks.cs); **nenhuma integração de cobertura alta no gameplay**.

## Componente e comparação preservada

`TriangleComponents.Split` agrupa faces que compartilham uma aresta não orientada com posições **exatamente iguais**, sem tolerância, soldagem ou reparo. Conserva índices da sequência de triângulos importada, separados dos IDs de objetos do Fallout. Resultados e listas de índices são imutáveis; contato só por vértice não conecta componentes.

No modelo Nature já auditado, os **1136 triângulos** formam **13 componentes**, tamanhos `[922,35,30,30,29,29,15,11,10,8,8,5,4]`. O principal tem **922 faces, 6 arestas de fronteira e zero arestas com incidência maior que dois**. Essas contagens não certificam um sólido fechado nem diagnosticam, sozinhas, buracos grandes.

A caixa antiga de 2 cm continua **`Rejected / SamplesInconsistent` na malha completa**, com contagens `[45,63,45,45,63,45]/70`. O mesmo ensaio sobre o componente principal dá **70/70 nas seis rotações modeladas**. O relatório conserva ambos: a seleção do componente não apaga nem transforma a recusa global em aprovação.

## Quatro partes candidatas

Coordenadas no espaço normalizado de apresentação; o modelo e seu SHA-256 continuam limitados pelo marco anterior.

| Parte | Centro local | Half-size local | Faixa Y | Largura local |
| --- | --- | --- | --- | --- |
| A | `(0.02,0.35,0.13)` | `(0.03,0.15,0.03)` | 0,20–0,50 | 6 cm |
| B | `(0,0.675,0)` | `(0.05,0.175,0.05)` | 0,50–0,85 | 10 cm |
| C | `(-0.01,1.025,-0.01)` | `(0.05,0.175,0.05)` | 0,85–1,20 | 10 cm |
| D | `(0.06,1.35,-0.04)` | `(0.04,0.15,0.04)` | 1,20–1,50 | 8 cm |

Cada parte usa a AABB envolvente recalculada em seis rotações. Todas apresentam **zero cruzamentos SAT contra os 1136 triângulos completos** e **25/25 amostras de paridade consistentes no principal** (cinco alturas × centro/quatro cantos, até quatro raios horizontais por amostra). A paridade da malha completa também é registrada por parte; pode ser inconsistente. As amostras não certificam o espaço entre elas nem a existência de madeira sólida.

As **88 fontes Vanilla e 138 RPU** recebem quatro partes agrupadas sob sua **chave original única**, mantendo ID, offset, PID/FID, hex, elevação e rotação. Também se verifica SAT na posição realmente apresentada de cada parte, com offsets de apresentação. Não são criados novos IDs de objetos nem assets.

Limites que impedem usar o conjunto no contrato atual:

- Os footprints locais A/B ficam separados na interface Y=0,5; B/C e C/D se sobrepõem. Isso descreve as caixas locais e as fontes atuais, todas em rotação zero. AABBs envolventes rotacionadas podem ter outra sobreposição.
- A AABB única envolvendo as partes cruza **`[70,163,164,70,163,164]` triângulos** nas seis orientações. Colapsar as partes nessa união acrescentaria proteção sem justificativa geométrica.
- Nenhuma parte isolada cobre todo o intervalo de referência exigido por `CoverHeight.Tall`. Não se adulterou `CoverSurface`, sua unicidade de chave ou `CombatCoverPolicy` para acomodá-las.

Estado do conjunto: **`ProposedSegments`**, `SolidCertified=false`, `RuntimeEligible=false`, `ExistingCoverContractCompatible=false`. Não comprova ataque no HUD, percepção 3D ou utilidade de combate.

## Verificação e reprodução

Na worktree `D:\Dev\FalloutRemakeIntegracao`:

- **544 grupos antes → 550 depois**. Seis novos grupos verificam arestas exatas, contatos só por vértice, posições próximas sem soldagem, índices originais, incidência de tetraedro/ilha aberta, não manifold, imutabilidade e dados inválidos.
- Build Godot **0 avisos/erros**. Auditoria headless Vanilla/RPU aprovada, checkpoints preservados, stderr vazio, zero fontes altas registradas.
- Regressões headless runtime/HUD aprovadas nos dois perfis: **6/6 verificações direcionadas**, incluindo as duas auditorias. A suíte integral de 26 etapas não foi repetida; sua última execução integral permanece a de `39347a6`.
- Revisão independente do código e dos resultados. Sem alterações de GLB, `.import`, instalação, contratos consolidados, saves ou preferências do usuário.

O comando continua `--cover-tall-audit-test`, conforme [reprodução do ensaio](cov-001-tall-source-audit.md#reprodução). Exige agora também `COV_TRUNK_COMPONENTS_OK` e `COV_TRUNK_SEGMENTS_OK`. Relatórios `.local/cov001-tall-audit-<hashMAP12>.json` passam ao **Schema 3** com `TrunkProxyDraft.SegmentedAudit`. É versão de relatório de QA, sem alteração do checkpoint v14.

Evidências locais: `.local/cov-segments-targeted-validation.json`, `.local/cov-segments-final-<perfil>-<check>.*.log`, `.local/cov-segments-synthetic-after.log` e `.local/cov-segments-build.log`.

## Próximo recorte

Definir e testar, de forma isolada, um contrato de **uma fonte original com vários volumes**, preservando o caminho clássico e a representação antiga. O contrato deve manter os vazios entre partes e não criar IDs fictícios nem usar a AABB da união. Um produtor alto opt-in e ataques no HUD só poderão vir depois dessa etapa e da justificativa explícita do volume autorado.

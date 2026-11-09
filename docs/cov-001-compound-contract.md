# Contrato isolado de uma fonte com vários volumes

Base `8b0b3b0`, continuidade dos [segmentos auditados do tronco](cov-001-trunk-segments.md). Implementado em [CompoundCover.cs](../src/Geometry/CompoundCover.cs), sem consumo por `WorldSession`, `CombatSession` ou pela política atual de tiro.

## Contrato e compatibilidade

- `CoverVolume`: caixa imutável com centro e half-size finitos, extents estritamente positivos e extremidades sem overflow. Não possui ID, hex ou elevação próprios.
- `CompoundCoverSource`: uma `SourceKey`, hex, elevação e rótulo `Low`/`Tall`, com lista imutável de volumes. Agregados Y validam somente o rótulo de altura; não preenchem intervalos vazios nem certificam material sólido.
- `CompoundCoverProfile`: fontes com chaves únicas, resultados ordenados e distintos por **fonte**, nunca por parte. Limites: **32 volumes por fonte, 4096 fontes e 8192 volumes no perfil**. As enumerações de entrada são limitadas antes da materialização completa.
- `source.Intersects(from,to)` calcula o **OR das partes**; não usa uma AABB envolvendo o conjunto. `Evaluate` conserva a adjacência ao defensor, o descarte de fontes atrás dele, as amostras de corpo fixas e a prioridade `Full > Corner > Half`.
- `FromLegacy` passa pelo validador existente de `CombatCoverProfile`, convertendo cada superfície válida em uma fonte com um volume. A matriz de testes conserva exatamente `Kind` e `Sources`, incluindo quinas, seis direções, paridades do grid, bordas e elevações.

Os objetos são imutáveis e as listas fornecidas são copiadas; compartilhar referências a um `CoverVolume` imutável não permite modificar o perfil. Não existem conversões implícitas nem sobrecargas que introduzam o perfil composto no combate atual. `CoverSurface`, `CombatCoverProfile`, `CombatCoverPolicy`, checkpoints e caminho clássico permanecem sem alterações.

O contrato valida **geometria e metadados**, não a autenticidade de uma chave perante um MAP nem o estado ativo de uma porta/objeto. Essa ligação precisa ser verificada antes de qualquer consumo pelo runtime.

## Evidências com dados reais

O ensaio `--cover-tall-audit-test` constrói o perfil composto localmente a partir das quatro partes de cada fonte original, preservando suas chaves:

| Perfil | Fontes | Volumes | Testemunhas de vão e contato |
| --- | ---: | ---: | ---: |
| Vanilla | 88 | 352 | 88 |
| RPU | 138 | 552 | 138 |

Para cada fonte, o próprio método `CompoundCoverSource.Intersects` verifica:

- Vão A–B: raio local `(0.02,0.50,0.06) → (0.02,0.50,0.09)` não atinge o conjunto; a caixa envolvente o bloquearia.
- Contato A: `(0.02,0.35,0.11) → (0.02,0.35,0.15)` atinge uma parte.
- Contato B: `(-0.02,0.675,0) → (0.02,0.675,0)` também atinge uma parte.

Os raios são convertidos para a posição apresentada de cada fonte, incluindo offsets e rotação. As fontes atuais estão em rotação zero; não se generaliza esse vão específico para todas as AABBs envolventes rotacionadas.

O relatório de QA passa ao **Schema 4**, com `TrunkProxyDraft.SegmentedAudit.CompoundContract`. O marcador `COV_COMPOUND_CONTRACT_OK` comprova a auditoria do contrato, não registro no combate. A caixa estreita anterior permanece `Rejected`, o conjunto continua sem certificação sólida e **zero fontes altas são ativadas**. O número de fontes fica separado do número de volumes.

## Validação

Na worktree `D:\Dev\FalloutRemakeIntegracao`:

- **550 grupos antes → 558 depois**. Oito grupos novos cobrem imutabilidade, geometrias inválidas, limites por fonte/total, enumeração limitada, duplicação de identidade, proveniência, vão `None` versus união `Full` e adaptação legada, incluindo `Corner`.
- Build Godot: **0 avisos/erros**. Auditorias compostas e regressões runtime/HUD aprovadas em Vanilla/RPU: **6/6 verificações direcionadas**, stderr vazio e checkpoints preservados.
- A suíte integral de 26 etapas não foi repetida; sua última execução integral permanece em `39347a6`. A etapa existente de auditoria exige o novo marcador, sem aumentar a contagem do runner.
- Sem alterações de assets, `.import`, instalação clássica, saves ou preferências do usuário.

Reprodução: comando `--cover-tall-audit-test` do [ensaio original](cov-001-tall-source-audit.md#reprodução). Evidências locais: `.local/cov-compound-targeted-validation.json`, `.local/cov-compound-final-<perfil>-<check>.*.log`, `.local/cov-compound-synthetic-after.log` e `.local/cov-compound-build.log`.

## Próximo recorte

O [vínculo isolado com fontes ativas](cov-001-compound-binding.md) foi validado, preservando filtros CE e invalidando capturas divergentes. O relatório atual é Schema 5. Próximo: projetar um adaptador experimental de combate em fixtures sintéticas, mantendo opt-in e bloqueadores CE. O contrato não autoriza produtor alto, aquisição de arma, HUD ou percepção 3D.

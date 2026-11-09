# Candidata de volume do tronco: definida e recusada

Base `39347a6`. Continuação da [auditoria alta Nature](cov-001-tall-source-audit.md), sem produtor alto no runtime.

## Definição e resultado

`TrunkProxyDraftChecks.CheckTrunkProxyDraft` define uma caixa no espaço normalizado de `BlastedForestBurntTreeStump01`:

```text
center   = (-0.14, 0.85, -0.08)
halfSize = ( 0.01, 0.65,  0.01)
Y        = [0.20, 1.50]
```

Largura local **2 cm**, apenas **1,6%** da largura de apresentação **1,25**. O SHA-256 do arquivo local precisa corresponder ao modelo auditado (`C3D428A26912E27FA780E273DAC4A3F27899D40996706BBD16C5404196503FDF`). São usadas as partes da malha efetivamente importada, com sua normalização. O hash identifica o GLB local; não é certificação criptográfica do cache de importação.

**Resultado verificado: `State=Rejected`, `Reason=SamplesInconsistent`, `SolidCertified=false`, `RuntimeEligible=false`.** A candidata não foi aceita como volume sólido. Isso não demonstra que todos os pontos inconsistentes estão fora da madeira: a paridade de uma malha com detalhes abertos pode ser ambígua. Não se isolou nem fechou artificialmente o componente principal para obter aprovação.

## Método e controles

- `TriangleBounds.Intersects` aplica os 13 eixos SAT a todos os **1136 triângulos**, incluindo contato com a caixa. Ausência de contato significa somente ausência de cruzamento com a superfície; uma caixa externa ou numa cavidade também pode ter zero cruzamentos.
- Em cada uma das seis rotações modeladas, a AABB envolvente é recalculada; não se usa a caixa local sem a expansão causada pela rotação.
- São avaliados centro e quatro cantos em **14 alturas**, totalizando **70 amostras por rotação**, com consistência de paridade em até quatro raios horizontais. Interseções duplicadas a até `1e-5` unidades são agrupadas. É um diagnóstico amostral, sem prova do volume entre amostras.
- A caixa mais larga (**4 cm**) e a verticalmente estendida (**Y 0,19–1,51**) são controles negativos distintos. A variante larga falha em quatro rotações; não se afirma que todas as suas orientações cruzam triângulos.

| Rotação modelada | Cruzamentos da candidata | Amostras com paridade consistente / 70 | Cruzamentos da caixa 4 cm | Cruzamentos com Y estendido |
| --- | ---: | ---: | ---: | ---: |
| 0 | 0 | 45 | 0 | 1 |
| 1 | 0 | 63 | 15 | 1 |
| 2 | 0 | 45 | 15 | 1 |
| 3 | 0 | 45 | 0 | 1 |
| 4 | 0 | 63 | 15 | 1 |
| 5 | 0 | 45 | 15 | 1 |

As **88 fontes Vanilla/138 RPU** mantêm chaves, IDs, offsets, PIDs/FIDs, hexágonos e rotações originais. Todas as rotações originais desses conjuntos são zero; as seis orientações acima são ensaios matemáticos separados, sem alteração do MAP. A caixa candidata também é reconstruída na posição real de cada objeto, incluindo seus offsets de apresentação, e não cruza seus triângulos renderizados. Um `CombatCoverProfile` isolado verifica o contrato existente, sem registro na WorldSession e sem ataque de gameplay.

## Validação e reprodução

Em `D:\Dev\FalloutRemakeIntegracao`:

- Suíte sintética: **540 antes → 544 depois**, incluindo quatro grupos novos de SAT (cruzamento sem vértice interno, contato, falsos positivos da AABB, degenerados, translação estreita e dados inválidos). Build Godot **0 avisos/erros**.
- `--cover-tall-audit-test`: Vanilla e RPU aprovam a **auditoria**, registrando a candidata **recusada** no relatório Schema **2**. Marcadores `COV_TALL_AUDIT_OK` e `COV_TRUNK_PROXY_DRAFT_OK`, saída zero, stderr vazio.
- Regressões `--cover-runtime-test` e `--cover-hud-test`: aprovadas nos dois perfis, preservando meia cobertura, opt-in, AP/munição, save/load e reset.
- A suíte integral de 26 etapas foi aprovada anteriormente em `39347a6`; neste incremento isolado, executou-se a validação direcionada acima. Nenhum asset, `.import`, dado original, contrato de combate ou checkpoint foi alterado.

Reutiliza o comando headless do [marco anterior](cov-001-tall-source-audit.md#reprodução). Os relatórios `.local/cov001-tall-audit-<hashMAP12>.json` agora incluem `TrunkProxyDraft`, variantes, amostras e caixas por fonte. Logs deste incremento: `.local/cov-trunk-{vanilla,rpu}.stdout.log`, `.local/cov-trunk-synthetic-after.log` e `.local/cov-trunk-regression-<perfil>-<check>.*.log`.

## Próximo recorte

A [auditoria por componente e segmentos](cov-001-trunk-segments.md) confirmou 922 faces no principal e quatro partes candidatas de 6–10 cm, preservando a recusa global desta caixa. O relatório atual é Schema 3. Próximo: definir um contrato de fonte original única com vários volumes, antes de propor qualquer uso em combate. Fontes altas e percepção 3D continuam pendentes; a candidata recusada não autoriza sua ativação.

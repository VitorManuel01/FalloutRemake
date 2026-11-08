# Auditoria de fonte alta Nature

Recorte de COV-001 sobre a base `d4856f9`: medir uma fonte alta **já apresentada** antes de produzir cobertura total/quina no runtime. O ensaio `--cover-tall-audit-test` está em [TallNatureCoverAuditChecks.cs](../src/Preview/TallNatureCoverAuditChecks.cs).

## Fonte e limites

`NaturePresentation.Resolve` mapeia três pares PID/FID do exterior ARTEMPLE (mapa **126**) para `BlastedForestBurntTreeStump01`, largura **1,25**. A altura importada normalizada é aproximadamente **2,2124**, acima do corpo de referência (`EyeHeight=1,5`). Não usa Boulder/Cliff: seus caminhos existem, mas não têm mapeamento ativo de objetos.

O ensaio lê os transforms reais das partes do MultiMesh, incluindo escala, rotação e ancoragem, e converte os bounds para coordenadas absolutas de `HexCenter`. Registra chave, ID, offset, PID/FID, flags, rotação, elevação, hash do MAP e SHA-256 do GLB. Conserva apenas árvores visíveis singlehex que continuam bloqueadoras de tiro na navegação original.

Procura posições caminháveis para testemunhas geométricas `Full` e `Corner` e as compara com interseções dos segmentos com os triângulos reais, nas duas orientações. A comparação usa três amostras do corpo fixo; não avalia transparência de materiais, animação ou percepção. AABB não representa automaticamente um tronco sólido: inclui raízes, galhos e espaços vazios.

A pistola PRO **8** e munição PRO **29** são fornecidas somente a sessões isoladas. Previsões e ataques recusados preservam AP, munição e RNG; previsões `Ready` não são executadas. `Full` exige recusa `AimBlocked`. `Corner` pode continuar recusada pelo bloqueio clássico CE, que permanece independente. As campanhas original e isolada preservam seus checkpoints; o MAP é verificado sem reescrita.

**Nenhuma fonte alta é registrada na WorldSession.** O produtor normal permanece restrito às rochas baixas; não muda preferências, saves, assets nem dados originais.

## Reprodução

Com `$GodotExe` e `$DataDirectory` apontando para executável console e instalação já verificados:

```powershell
dotnet run --project tools/TempleInspector/TempleInspector.csproj -- --self-test
dotnet build "Fallout Remake.csproj"
& $GodotExe --headless --path . -- --data-dir $DataDirectory --cover-tall-audit-test
```

Sucesso exige `COV_TALL_AUDIT_OK`, saída zero e logs Godot sem erros. Relatórios ficam em `.local/cov001-tall-audit-<hashMAP12>.json`, fora do Git. Ausência do modelo/cache ou de testemunhas verificáveis é falha explícita, sem fonte alta inventada.

## Resultados verificados em 07/11/2026

Validação na worktree `D:\Dev\FalloutRemakeIntegracao`: **540 grupos sintéticos antes/depois**, build **0 avisos/erros**, suíte completa ampliada de 25 para **26/26 etapas em Vanilla e RPU**. A nova etapa `godot-cover-tall-audit` exige o marcador e a verificação estrita dos logs.

| Perfil | Árvores medidas | Fonte da testemunha (offset) | Full: origem → alvo | Corner: origem → alvo |
| --- | ---: | ---: | --- | --- |
| Vanilla | 88 | 52176 | 14471 → 16068 | 14466 → 16068 |
| RPU | 138 | 59416 | 14263 → 16070 | 15062 → 16070 |

Nessas quatro testemunhas, a AABB indica proteção, mas os três segmentos não atingem triângulos. Um controle positivo separado atinge a malha no raio lateral direito (Vanilla `14474 → 16068`; RPU `14265 → 16070`). Todas as previsões dessas testemunhas continuam `AimBlocked` pela regra clássica, com **7 AP, 12 balas e zero chamadas RNG**, preservados. Não comprovam tiros permitidos por quina na campanha.

Modelo local: SHA-256 `C3D428A26912E27FA780E273DAC4A3F27899D40996706BBD16C5404196503FDF`, **1136 triângulos**, altura medida **2,212404**. Os relatórios guardam as identidades completas e os bounds por fonte.

Manifestos locais das suítes completas:

- Vanilla: `.local/temple-validation-20261107-231714-4069237b/manifest.json`.
- RPU: `.local/temple-validation-20261107-232248-b5fb0295/manifest.json`.

As armadilhas RPU continuam aprovadas: **18 fontes**, descoberta/desarme, 25 XP e persistência. A revisão independente aprovou o código condicionada às duas suítes completas, agora satisfeitas. Nenhum GLB, `.import` ou arquivo da instalação foi alterado. A worktree de origem tinha caches de texturas incompletos; a execução final foi feita na integração, com suas dependências existentes, sem regeneração de assets. Cópias extras de cache tentadas na origem foram removidas após conferência contra a principal.

## Próximo recorte

A [candidata de volume do tronco](cov-001-trunk-proxy-draft.md) foi definida e recusada por paridade inconsistente na malha completa. O relatório Schema 2 preserva essa distinção. Próximo: auditar o componente principal e uma representação por segmentos antes de qualquer produtor alto opt-in ou ataque no HUD. A percepção 3D continua fora deste ensaio.

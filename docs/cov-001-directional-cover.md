# COV-001: núcleo opcional e ensaio com cenário medido

O núcleo descrito abaixo foi integrado na main em `3efe15b`. A branch atual acrescenta o opt-in de rochas baixas na WorldSession/HUD, com preferência independente e validações próprias: [cov-001-world-cover.md](cov-001-world-cover.md). As evidências históricas abaixo pertencem ao primeiro incremento.

Base `b6d9ee3`, branch `codex/directional-cover`, worktree `C:\Users\VITOR\.codex\worktrees\directional-cover\FalloutRemake`. CONT-007 permanece separado em `D:\Dev\FalloutRemakeCodex`; seus testes e checkpoint v14 não estão incluídos nesta branch. Nenhum commit ou push realizado pelo implementador.

A transferência dos 19 arquivos revisados para `integration/work` e sua promoção à base principal são registradas em [integration-cov-001-2026-11-05.md](integration-cov-001-2026-11-05.md). As evidências abaixo pertencem à worktree de origem; o registro contém as validações próprias da integração.

## Implementado

- [CombatCoverProfile](../src/Geometry/CombatCover.cs) recebe fontes identificadas e AABBs explícitas. Consulta as seis vizinhanças do defensor, direção e elevação; combina a proteção mais forte sem somar objetos. Valida identidades, limites e coordenadas finitas, inclusive overflow de extremos.
- `CombatSession(..., cover: profile)` habilita a política opcional. Sem perfil, conserva o comportamento clássico. Apenas cenário singlehex cadastrado pode deixar o tiro passar por cima de um obstáculo baixo; fontes desconhecidas/inativas não acrescentam proteção nem removem bloqueadores. Paredes, portas, criaturas e multihex não podem virar cobertura baixa.
- Regra experimental recomendada em [DEC-002](roadmap/architecture-and-design-decisions.md#dec-002-mecânica-e-penalidades-de-cobertura-posicional): meia cobertura **−20 no acerto e +10 AC nominal**; quina **−40 no acerto** quando a linha CE continua livre; total **0% e ataque recusado** sem gastar AP, munição ou RNG. A AC real, DT/DR e dano permanecem inalterados. Melee conserva seus bloqueadores; arremessos usam a política de projéteis.
- `DetermineToHit` unifica previsão, resolução, alvos secundários de rajada, simulação de fogo amigo e avaliações de posição da IA. Cobertura total interrompe a linha da rajada; um arremesso perdido contra proteção total para no hex da fonte, sem atingir o protegido.

`ToHitBreakdown.TargetArmorClass` já inclui o bônus de cobertura antes do ajuste de munição e do clamp de AC em zero; `CoverArmorClassBonus` é nominal e não deve ser subtraído novamente. A penalidade direta é aplicada ao valor bruto antes do clamp de chance em 5–95. Bloqueio total usa 0, não o piso de 5.

## Medição e reprodução

[MeasuredCoverChecks.cs](../src/Preview/MeasuredCoverChecks.cs) transforma os oito cantos da AABB importada por sua colocação real na cena, uma única vez, e repõe a origem X/Z de `HexCenter`. Registra chave, PID, FID, offset, modelo e hash do GLB sem modificar os arquivos. Não reaplica os transforms das partes já reunidos na AABB. Medição/hash são restritos a testes; ausência do GLB original não derruba o renderizador normal.

RockS01 tem altura normalizada aproximada de **0,757686 unidade**. O ensaio seleciona a própria fonte na navegação real, verifica previsão/resolução em um combate isolado e comprova checkpoint da campanha idêntico. Exporta posições, resultado e geometria em `.local/cov001-native-<maphash>.json`.

```powershell
dotnet run --project tools/TempleInspector/TempleInspector.csproj -- --self-test
& '<godot-console.exe>' --headless --path '<worktree>' -- --data-dir '<fallout2>' --cov-native-test
```

`--cov-native-test` carrega Arroyo como sessão de teste, mede e encerra. Não concede progressão, não altera o início normal da campanha e não ativa cobertura nos combates da `WorldSession`.

## Evidências

- Base: **494 grupos**; resultado: **510 grupos aprovados**, incluindo 16 grupos de cobertura, quinas nas seis direções, previsão/resolução, AC/munição, ataques recusados sem efeitos, fogo amigo, rajadas e queda da lança.
- Compilação Godot C#: **zero erros e avisos**.
- Vanilla completo: **23/23**; manifesto `.local/temple-validation-20261106-013835-4327dbe7/manifest.json`.
- Ensaio dedicado final: **30 candidatas Vanilla e 31 RPU**, com `COV_NATIVE_PROFILE_OK`, sem erros ou avisos. Logs `.local/cov001-native-{vanilla,rpu}.stdout.log`; geometria exportada para os hashes `0EDCDFF2AFB6` e `DD8C7B1BAC13`.
- RPU base completo: **23/23**, usando a visão isolada sem o complemento de áudio; manifesto `.local/temple-validation-20261106-015759-c48466e4/manifest.json`.

A configuração RPU atual inclui `mods/talking_heads_audio.dat`, que fornece `scripts/actemvil.int` com SHA-256 `B9DF05C3097339CCC37B816B2310E6C3FEAC3D945134A0455BB7D402CAF422EE`. O relatório limitado espera `90BB2DEDB030FF518B4897C729A4EE30642B76962E3286607BC37843B948C7F9`, confirmado no `mods/rpu.dat` base. A suíte completa nessa configuração falha também na main inalterada. O ensaio geométrico dedicado passa com o complemento presente; isso não comprova compatibilidade dos seus scripts de narrativa.

Para testar o RPU base foi criada uma visão isolada, com hardlinks dos arquivos existentes, junction de `data/` e um `mods_order.txt` próprio contendo apenas `rpu.dat`. Caminho registrado em `.local/cov001-rpu-base-path.txt`. A instalação, seus arquivos e sua configuração não foram reescritos; `fallout2.exe` é apenas lido pelo auditor de tabelas críticas.

O launcher DLL apresentou duas falhas no teste preexistente `VisualPreferencesTests:72`; o apphost executou os mesmos 510 grupos. `Validate-Temple.ps1` usa agora o apphost gerado pelo projeto, consistente com `dotnet run`. Não houve alteração no teste nem em `AtomicFileReplacement`; a causa da diferença entre os hosts não foi demonstrada.

## Limites e continuidade

O primeiro incremento foi um núcleo opcional com **ensaio isolado em dados reais**, sem ativação na campanha. O incremento WorldSession/HUD da branch atual mantém a opção desligada por padrão e a persiste fora dos checkpoints; ver o documento acima. A recomendação DEC-002 não altera o modo clássico.

O corpo usa referências fixas: olho 1,5, alvo 1,0, amostra inferior 0,2 e raio lateral 0,25, em unidades lógicas. Não há ajuste por postura, região de mira ou tamanho real da criatura. AABBs são proxies; a consulta é local ao defensor, não colisão 3D universal de projéteis. As fontes são um snapshot da navegação ao abrir o combate. Os acertos acidentais CE não ganham uma nova rolagem de meia cobertura; proteção total registrada interrompe o impacto/queda.

Continuidade após a [integração WorldSession/HUD](integration-world-claude-2026-11-06.md): verificar a apresentação de um ataque com cobertura pelo runner isolado e ampliar fontes altas/quinas/percepção. Headless não comprova fidelidade gráfica. A [integração CONT-007](integration-cont-007-2026-11-06.md) preserva os dois conjuntos de testes e valida o ciclo de recompensa/save-load v14 com COV ligado.

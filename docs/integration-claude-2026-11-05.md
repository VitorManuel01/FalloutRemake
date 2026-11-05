# Integração do Claude até a099af8

Integração local de `agent/claude-work` (`a099af8e7913b847c0a44fbbb2c5a5e462e2c2ea`) sobre `main` (`9962406`), preparada em `D:\Dev\FalloutRemakeIntegracao`. O commit de integração preserva os commits de origem como ancestrais. Não houve push.

## Escopo e evidências

- Arquitetura visual do Templo: contornos dos sprites originais, juntas e pontas de paredes, fosso, portas animadas, parede selada/explodida e moldura de ferro. Implementação em `TempleArchitecture`, `WallFootprint`, `SpriteSilhouette`, `TemplePit` e `TempleArchitecturePreview`.
- Detecção RPU por `mods/rpu.dat` em `GameData.DetectProfile`; cache por diretório em `TemplePreview.DirectoryIsRpu`.
- IA de armas em `CombatAi` / `CombatSession`: escolha de modo, segurança de rajada, recarga e fallback natural. A cobertura é sintética; as criaturas dos mapas atuais continuam com ataques naturais. Ver [limitações](ai-firearms-2026-11-04.md#diferenças-e-limitações).
- Nenhuma alteração adicional em C# foi necessária para integrar o diff revisado. Checkpoints e dados clássicos permanecem sob os contratos existentes.

## Dependências locais de assets

`Assets/TempleOfTrials/Godot_Cega_Inca_glTF/` foi copiado da worktree Claude para a integração e a principal: **186 arquivos idênticos por SHA-256**. O kit `Godot_Modular_glTF` continua fornecendo as vinhas. Assets e caches gerados estão ignorados pelo Git.

Os caches importados correspondentes e o índice de UIDs do Godot foram disponibilizados em `.godot/`, sem regenerar modelos ou sidecars `.import`. A primeira execução foi interrompida após avisos de UIDs ausentes; ela não é evidência de aprovação. Depois de corrigir o cache local, o Vanilla passou sem esses avisos. Os hashes estão em `.local/codex-integration-kit-hashes.json` na worktree de integração.

## Validações desta integração

- Base anterior: **482 grupos sintéticos aprovados**. Resultado integrado: **494 grupos aprovados**, também confirmados pelo revisor independente na origem.
- Revisão independente de `main..a099af8`: aprovada, sem achados bloqueantes.
- Vanilla: **23/23 etapas aprovadas**, incluindo builds, testes sintéticos, relatórios de dados originais e Godot `--headless`.
- Manifesto Vanilla: `D:\Dev\FalloutRemakeIntegracao\.local\temple-validation-20261105-223803-365186a5\manifest.json`.
- RPU: **23/23 etapas aprovadas**, com os mesmos critérios do Vanilla, sem erros ou avisos do Godot.
- Manifesto RPU: `D:\Dev\FalloutRemakeIntegracao\.local\temple-validation-20261105-224154-b0671101\manifest.json`.
- Comando reproduzível: `powershell -File tools/Validate-Temple.ps1 -GodotExe "<godot-console.exe>" -DataDirectory "<fallout2>" -TimeoutSeconds 600`.

Headless confirma execução e os contratos dos testes; não confirma fidelidade visual, renderização ou ausência de vazamentos de memória. Nenhuma janela foi aberta no desktop ativo.

## Continuidade

O próximo marco oficial continua sendo **CONT-007**: materializar a custódia de `152` Caps e do cantil de Vic concedidos por `Node015`, com peso e persistência, conforme [PROJECT_STATUS.md](PROJECT_STATUS.md#6-próximo-marco-oficial-frente-a). Esta integração não implementa esse marco.

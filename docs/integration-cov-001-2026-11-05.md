# Integração do núcleo opcional de COV-001

Transferência local de `codex/directional-cover`, base `b6d9ee37facc368dce52697c675cea105c6dd696`, para `integration/work` em `D:\Dev\FalloutRemakeIntegracao`. O integrador cria o commit após a revisão independente e promove `main` por fast-forward. Sem push.

## Escopo

- Os 19 arquivos do manifesto de origem foram copiados explicitamente e conferidos por SHA-256. Manifesto preservado em `.local/cov001-source-manifest.json`; apenas documentação recebeu ajustes específicos da integração.
- `CombatCoverProfile`, política opcional de `CombatSession`, previsão/resolução/IA e testes sintéticos. O ensaio Godot mede as pedras reais e verifica um combate isolado, sem alterar a campanha.
- A cobertura **não está ativada na WorldSession nem no HUD**. O combate padrão permanece clássico; checkpoints permanecem nos contratos anteriores.
- CONT-007 e checkpoint v14 continuam pendentes na worktree `D:\Dev\FalloutRemakeCodex`. Nenhum arquivo dessa frente foi transferido; sua integração deve combinar os dois conjuntos de testes.
- Nenhum asset, sidecar `.import` ou dado/configuração da instalação clássica foi alterado. Foram usados os assets e caches locais já existentes.

## Validação na área de integração

- Antes da transferência: **494 grupos sintéticos aprovados**.
- Depois da transferência: **510 grupos aprovados** pelo comando `dotnet run --project tools/TempleInspector/TempleInspector.csproj -- --self-test`; log `.local/cov001-integration-synthetic.log`.
- Vanilla completo: **23/23 etapas aprovadas**, incluindo `COV_NATIVE_PROFILE_OK` e 510 grupos; manifesto `.local/temple-validation-20261106-024124-73285476/manifest.json`.
- RPU base completo: **23/23 etapas aprovadas**, incluindo `COV_NATIVE_PROFILE_OK` e 510 grupos; manifesto `.local/temple-validation-20261106-024512-1027b2ac/manifest.json`.
- Os ensaios integrados registraram **30 superfícies Vanilla e 31 RPU base**, campanha inalterada e stderr do preview vazio. Compilações sem erros ou avisos.
- Revisão independente do código transferido: aprovada por `inspect_cover_integration`, confirmando os 14 hashes de código, runner e testes. A aprovação final do conjunto staged é pré-requisito do commit; seu parecer e os hashes finais ficam em `.local/cov001-integration-manifest.json`.

O RPU instalado inclui `talking_heads_audio.dat`, cujo `scripts/actemvil.int` diverge do hash aceito pelo relatório limitado. Essa falha foi reproduzida também na main anterior, sem COV-001. A suíte completa RPU usa a visão isolada do RPU base registrada em `.local/cov001-source-manifest.json`, com configuração própria e sem reescrever a instalação. O ensaio geométrico da origem passou também com o complemento de áudio presente; isso não valida sua narrativa.

Todos os testes Godot usam `--headless`. Esses resultados não comprovam fidelidade gráfica. Comando da suíte completa:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools/Validate-Temple.ps1 -GodotExe '<godot-console.exe>' -DataDirectory '<dados>' -TimeoutSeconds 600
```

## Continuidade

Próximo incremento de COV-001: fornecer um perfil medido à WorldSession por opção experimental explícita e apresentar os modificadores no HUD, mantendo o modo clássico. Ver [escopo e limitações](cov-001-directional-cover.md).

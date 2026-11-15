# Containers do Claude na worktree Codex

Em 15/11/2026, os 38 arquivos locais de `D:\Dev\FalloutRemakeClaude\Assets\Containers` foram copiados com verificação SHA256 para a mesma pasta relativa na worktree Codex. Modelos, texturas e configurações de importação foram preservados; não houve reexportação de malhas. Origem, bytes e hashes por arquivo: [world-models.json](../ui/containers/world-models.json).

O código `TempleProps.cs` já era idêntico ao do Claude, descontando CRLF/LF. A integração que faltava eram os arquivos locais, ignorados pelo Git:

| Sprite de origem | Modelo de mundo |
| --- | --- |
| arvase1.frm | MS09AncientPot.glb |
| arvase2.frm | gomorrahvase01.glb |
| arbones.frm | BonesRibCagePelvis.glb |

O catálogo também conserva `gomorrahvase.glb` da pasta do Claude. O baú continua no kit existente `Bau_Madeira_chest1`, com o clipe `Abrir` já mapeado. Nenhum ID, inventário, checkpoint ou sprite de interface foi alterado.

Verificação: `.local/containers-import.log`, importação headless aprovada; `.local/containers-visual.json`, `Passed: true`, desktop de entrada inalterado e log de erro vazio. O cenário FriendlyWorld passou com os modelos carregados, sem `TEMPLE_PROP_UNAVAILABLE`, incluindo realce Alt, hover, aproximação, transferência, portas, corrida, ataque e mira. A captura `containers-visual.friendly-alt.png` mostra o pote real substituindo o cubo provisório.

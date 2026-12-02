# Guia de Workflow e Desenvolvimento — FalloutRemake

> **Referência Obrigatória:** [AGENTS.md](../AGENTS.md)  
> **Status dos Sistemas:** [PROJECT_STATUS.md](PROJECT_STATUS.md)

Este guia documenta os comandos reais, verificados e reprodutíveis para compilação, testes, validação de assets e execução no projeto **FalloutRemake**.

---

## 1. Princípios Operacionais e Regras de Segurança

1. **Regra de Ouro do Desktop Isolado:**
   - **NUNCA** abra instâncias gráficas do Godot ou do jogo no desktop ativo do usuário.
   - Para validações automatizadas de engine, use sempre o modo `--headless`.
   - Para capturas de tela visuais ou inspeções em janela, execute obrigatoriamente [tools/Run-QuietGodot.ps1](../tools/Run-QuietGodot.ps1) (que inicializa a instância em um desktop virtual Win32 isolado sem trocar o desktop de entrada do usuário).
2. **Protocolo C# (.NET 8):**
   - Execute a suíte de testes sintéticos **antes e depois** de qualquer alteração relevante em C#:
     ```powershell
     dotnet run --project "tools/TempleInspector/TempleInspector.csproj" -- --self-test
     ```
   - O projeto possui 335 grupos de teste sintéticos que rodam em ~1,4 segundo (tempo medido) e não dependem do Godot.

---

## 2. Configuração do Ambiente e Dependências

### Dependências Necessárias
* **.NET 8 SDK** (para compilar tanto o jogo quanto as ferramentas CLI).
* **Godot 4.7 Mono (C#)**: Utilizar a versão console (`*_console.exe`) para saída direta em terminal.
* **Instalação clássica de Fallout 2**: Diretório contendo os arquivos originais (`master.dat`, `patch000.dat` e pasta `data/`).

### Configuração de Caminhos Locais
O jogo e as ferramentas leem os caminhos locais a partir de `.local/preview-settings.json` na raiz do projeto (arquivo ignorado pelo Git). Exemplo de configuração nesta estação de trabalho:

```json
{
    "GameDataDirectory": "D:\\Games\\fallout2\\Fallout 2 English"
}
```

> [!NOTE]
> Se o arquivo `.local/preview-settings.json` não existir em uma nova máquina, a interface de prévia solicitará que o usuário aponte a pasta de dados ou você poderá criá-lo manualmente com o caminho correspondente.

---

## 3. Comandos de Compilação e Execução

### A. Compilação dos Projetos (.NET 8)
Comandos 100% portáveis que funcionam em qualquer ambiente com .NET 8 SDK:

```powershell
# 1. Compilar o projeto principal do Godot (.NET / C#)
dotnet build "Fallout Remake.csproj" -v m --nologo
# Tempo medido: ~1,1s

# 2. Compilar a ferramenta de console TempleInspector
dotnet build "tools/TempleInspector/TempleInspector.csproj" -v m --nologo
# Tempo medido: ~1,0s
```

---

### B. Testes Sintéticos Unitários (< 2 segundos)
Totalmente portável. Testa os subsistemas `src/Import`, `src/Geometry` e `src/Runtime` sem inicializar o Godot e sem precisar dos dados originais:

```powershell
dotnet run --project "tools/TempleInspector/TempleInspector.csproj" -- --self-test
```
*Saída esperada:* `335 synthetic test groups passed.` (tempo medido: ~1,4s).

---

### C. Relatórios de Auditoria de Dados Originais
Requer o caminho da instalação original de Fallout 2 (passado via `--data-dir`):

```powershell
# Execução direta via DLL compilada
$DATA_DIR = "D:\Games\fallout2\Fallout 2 English"

# Relatório de estado do templo e portas (tempo estimado: ~0,5s)
dotnet "tools/TempleInspector/bin/Debug/net8.0/TempleInspector.dll" --data-dir $DATA_DIR --temple-state-report

# Relatório de diálogo e dependências da Anciã de Arroyo (tempo estimado: ~0,5s)
dotnet "tools/TempleInspector/bin/Debug/net8.0/TempleInspector.dll" --data-dir $DATA_DIR --arroyo-elder-report

# Relatório de baús e contêineres originais (tempo estimado: ~0,5s)
dotnet "tools/TempleInspector/bin/Debug/net8.0/TempleInspector.dll" --data-dir $DATA_DIR --temple-chest-report
```

---

### D. Validação Integrada Completa (Suíte de 20 Etapas)
Orquestra builds, 335 testes sintéticos, 14 relatórios de dados e testes in-engine do Godot em modo `--headless`:

```powershell
$GODOT = "D:\Downloads\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
$DATA_DIR = "D:\Games\fallout2\Fallout 2 English"

powershell -File tools/Validate-Temple.ps1 -GodotExe $GODOT -DataDirectory $DATA_DIR
```
*Saída esperada:* JSON consolidado com `Passed: True` e 20 etapas aprovadas (tempo medido no manifesto mais recente: ~88 segundos, registrado em `.local/temple-validation-<data>-<id>/manifest.json`).

> [!WARNING]
> A aprovação no `Validate-Temple.ps1` atesta que os métodos assíncronos in-engine completaram e que não houve exceções não tratadas ou mensagens de erro registradas no log. **Ela não atesta fidelidade visual gráfica** (pois roda em modo `--headless`) **nem ausência de vazamentos de memória** (nenhum profiler de heap é executado).

---

### E. Testes Pontuais in-Engine (Headless)
Você pode rodar testes específicos do Godot sem executar toda a suíte de 20 etapas:

```powershell
$GODOT = "D:\Downloads\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"
$DATA_DIR = "D:\Games\fallout2\Fallout 2 English"

# 1. Teste de modelos e picking de Natureza (tempo medido: ~3,3s)
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --nature-test

# 2. Teste completo de regras e fluxo de prévia (tempo medido: ~55s)
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --preview-test
```

---

### F. Importação Headless de Assets 3D no Godot
Sempre que novos arquivos `.glb` forem adicionados ou modificados em `Assets/`, execute o editor do Godot em modo headless para gerar/atualizar os metadados `.import`:

```powershell
$GODOT = "D:\Downloads\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64\Godot_v4.7.2-stable_mono_win64_console.exe"

& $GODOT --headless --path "C:\Dev\FalloutRemake" --editor --quit
```

---

### G. Editor Visual Híbrido de Mapas (Padrão Oficial para Todos os Mapas)
O plugin `addons/fallout_map_editor` + camada `maps_authored/<mapa>_e<elev>/` é o padrão oficial para edição visual de **qualquer mapa** da RPU (Arroyo, Klamath, Rat Caves, Temple of Trials, Den, Modoc, etc.):

```powershell
# Exportar qualquer mapa/elevação da RPU para cena editável (.local/editor_scenes/):
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --export-editor-scene --editor-map klatoxcv --editor-elev 0

# Gerar catálogo JSON completo de todos os mapas RPU para o seletor do dock:
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --list-editor-maps

# Inicializar volume Voxel/SDF 3D (cave_walls.fvox) para qualquer mapa/elevação:
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --init-cave-voxels --editor-map klatoxcv --editor-elev 0

# Validar Layer-2 overrides + Voxel/SDF 3D em headless:
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --map-authoring-test
& $GODOT --headless --path "C:\Dev\FalloutRemake" -- --data-dir $DATA_DIR --cave-voxel-test
```

> Use `--no-authored-overrides` ao auditar a base procedural pura sem remover arquivos em `maps_authored/`.

---

## 4. Matriz de Escolha de Testes

Utilize esta matriz para escolher a validação adequada para o escopo da sua tarefa, minimizando o tempo de espera:

| Escopo da Modificação | Teste Recomendado | Tempo (Medido / Estimado) | Pré-requisitos | O que efetivamente comprova |
| :--- | :--- | :--- | :--- | :--- |
| **Documentação (`docs/`, `*.md`)** | `dotnet build` dos dois projetos | ~2,1s *(medido)* | Apenas .NET 8 SDK | Ausência de quebras de compilação C# |
| **Domínio (`src/Import`, `src/Geometry`, `src/Runtime`)** | `TempleInspector --self-test` | ~1,4s *(medido)* | Apenas .NET 8 SDK | 335 regras unitárias, parsers e migrações de checkpoint |
| **Dados / Scripts / Parsers (`src/Import`)** | Testes sintéticos + `--<relatorio>-report` | ~3s *(estimado)* | .NET 8 + pasta do Fallout 2 | Conformidade com offsets originais e reconstrução byte a byte (`MapLayoutWriter.Verify`) |
| **Apresentação / HUD / Câmera (`src/Preview`)** | `Godot --headless --preview-test` | ~55s *(medido)* | .NET 8 + Godot + pasta do Fallout 2 | Execução dos métodos in-engine sem crash ou erros no log |
| **Assets 3D / Shaders (`Assets/`, `NatureModels.cs`)** | `Godot --headless --nature-test` | ~3,3s *(medido)* | .NET 8 + Godot + pasta do Fallout 2 | Carregamento dos modelos de natureza e picking 3D |
| **Fechamento de Marco / PR** | `tools/Validate-Temple.ps1` completo | ~88s *(medido)* | Suíte completa (20 etapas) | Pipeline sequencial completo aprovado com manifesto |

---

## 5. Boas Práticas para Agentes de IA

1. **Preservação de Dados Originais:** Nunca altere ou sobrescreva arquivos em `D:\Games\fallout2\...`. Qualquer alteração deve ocorrer exclusivamente no repositório de trabalho.
2. **Arquivos Locais e Git:** Não comite arquivos sob `.local/`, binários em `bin/` ou `obj/`, nem arquivos temporários criados para testes.
3. **Padrão de Código:** O código de domínio deve continuar estritamente desacoplado do Godot. Não adicione `using Godot;` dentro de `src/Import`, `src/Geometry` ou `src/Runtime`.

### Importação de armas de fogo

- Confirme a pose de terceira pessoa pelo registro da arma, por seus OMODs padrão e pelos HKX correspondentes. Use o `WPNAssemblyPose` da família selecionada para medir a mão dominante e, quando houver apoio, a outra mão em relação ao osso `Weapon`. Registre em `FirearmPack.cs` de qual arquivo veio cada encaixe.
- Confira saque e guarda no comportamento de terceira pessoa da própria arma. Nas famílias atuais, o modelo passa do coldre para a mão em `weaponDraw` e volta ao coldre no retorno ao estado base. Ao iniciar deslocamento durante a guarda, a locomoção tem prioridade.
- Arma guardada e ainda equipada fica no coldre do Classic Holstered Weapons v1.10 (`FirearmHolsterMount` em `FirearmPack.cs`): pistolas em `WeaponPistolUp` sob `RLeg_Thigh`, armas longas (`TwoHanded`) em `WeaponRifleBone` sob `Chest`. Os ângulos e deslocamentos vêm da tabela do `ClassicHolsteredWeapons.dll` (offset de arquivo `0x7D218`). A rotação aplicada é a transposta da `SetEulerAngles` do F4SE; sem a transposição, a pistola fica espetada para fora da coxa. Na mão esquerda o encaixe é espelhado (`LLeg_Thigh`). O `--pistol-presentation-test` confere o coldre nas duas mãos (`FIREARM_HOLSTER_POSE`) e captura `holster-right.png`/`holster-left.png`.
- Preserve as rotações do punho e do antebraço do clipe. Se a pegada genérica deixar os dedos abertos ou atravessando a arma, aplique as rotações locais das falanges do `WPNAssemblyPose` correspondente à mão em uso. Durante saque, recarga e guarda, use as falanges do próprio clipe.
- Use o ponto de disparo do NIF para alinhar a pose ao mesmo destino que produz o traçante. Valide saque, mira e recarga na RPU com `--pistol-presentation-test --firearm-pid <PID>`. Para a 10mm SMG, rode também `--firearm-burst-test`, que confere o alinhamento de cada tiro. Para capturas, use `Run-QuietGodot.ps1 -Check Pistol -FirearmPid <PID>` com os argumentos do executável, do projeto, da RPU e do arquivo de saída.
- Fogo de cenário do FO4: `python tools/Export-Fo4FireFx.py` lê dos BA2 do Fallout 4 os sistemas de partículas do fogo (`MPSFireMed01`, `MPSFireSmall01/02`, `MPSSmokeFireMed01`) e a luz `FireFlickerLight01`, e grava `Assets/Effects/Fo4Fire/fo4_fire_fx.json` com as texturas DDS originais (ignorados pelo Git; sincronize junto com `Assets/Props/Fo4Campfire/`, a fogueira `CampFireMed01_Off` convertida pelo `FalloutAssetPipeline`). `--fo4-fire-test` (captura: `Run-QuietGodot.ps1 -Check Fo4Fire`) confere em Klamath Downtown a fogueira do FO4, o fogo `FXFireMed01` (chama e fagulhas de `MPSFireMed01`; a fumaça preta é do `FXFireMedSmokey01` e não entra) com a fumaça clara de chaminé `SmokeStackSmallHalf` reduzida (acréscimo nosso), os sistemas de cada fogo com o tamanho do NIF, as texturas e a luz seguindo a curva do FO4 (`FO4_FIRE_OK`).
- Gore do FO4 em Klamath: `--fo4-gore-test` (captura: `Run-QuietGodot.ps1 -Check Fo4Gore`) confere que os mortos do matadouro, a mesa de açougueiro (`table7`), os barris de sangue (`barrel04/05`), os restos de brâmane (`dedbrom*`) e os ossos (`bone05`) são conjuntos de `Fo4GoreCatalog` (modelos do FO4 em `Assets/Props/Fo4Gore`, convertidos pelo `FalloutAssetPipeline`; sangue como decalque com as texturas `Textures\Decals` do FO4 em `Assets/Effects/Fo4Blood`), sem nenhum `Kla_Gore_*` (`FO4_GORE_OK`).
- VATS 3D (tiro mirado): `--vats-test` abre o VATS na formiga do Templo, confere chances/AP contra o `CombatSession`, a troca e a volta da câmera, e ataca os olhos; depois, numa luta com duas formigas, troca de alvo dentro do VATS (←/→, A/D, Tab ou as setas do topo) sem gastar AP e ataca o alvo trocado (`VATS_TARGETS_OK`); por fim enfileira tronco e cabeça (fixture de AP como no Bloco C), confere a recusa por falta de AP e o Backspace, e executa a fila tiro a tiro (`VATS_QUEUE_OK`); e o kill cam: quatro golpes no tronco de uma formiga com 1 HP (fixture), a sequência na câmera do VATS, o golpe fatal em câmera lenta (`Engine.TimeScale` 0,3), os golpes seguintes descartados pela revalidação e a volta da câmera isométrica, do HUD e da velocidade normal (`VATS_KILLCAM_OK`, semente 2031). No Mr. Handy do Canyon, `--vats-handy-test` (captura: `-Check VatsHandy`) confere que manipuladores, propulsores, regulador e sensores acendem as partes próprias do modelo FO4 (`VATS_HANDY_OK`). Captura: `Run-QuietGodot.ps1 -Check Vats` (use caminhos absolutos em `-CapturePath`). Nomes das regiões por criatura contra os dados reais: `TempleInspector -- --data-dir <RPU> --vats-names-report` (sai com erro se algum nome do `combat.msg` ficar sem tradução).

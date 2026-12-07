# Publicando o Target Keeper

Primeira publicação: versão 1.0, jogo 1.3.1. Código-fonte: https://github.com/victor47n/core-keeper-target-keeper

## 0. Antes de tudo: testar no jogo
Testado no jogo 1.3.1 (mira, trava, controle, antecipação, filtros). Repita depois de cada mudança no código.

1. Rode `dotnet build tools/Check.csproj` (compila contra as DLLs do jogo e roda a checagem de segurança). Precisa da pasta `tools/ModSecurityCheck` do repositório principal (`..\tools\ModSecurityCheck`).
2. Copie `mod/` para `CoreKeeper_Data\StreamingAssets\Mods\TargetKeeper` e abra o jogo. Desinscreva-se do item da Steam antes, para não rodar duas cópias.
3. No `Player.log` deve aparecer a linha de carga do mod e "has passed code security verification".

## Arquivos
| Arquivo | Para quê |
|---|---|
| `mod/` | Conteúdo do mod enviado para a Steam |
| `dist/TargetKeeper-<versão>.zip` | O mesmo conteúdo zipado, para o mod.io. Gere com `.\tools\build-modio-zip.ps1` |
| `publishing/cover.jpg` | Capa enviada: 1280×720, abaixo de 1 MB |
| `publishing/cover-source.jpg` | Original do Gemini (não é enviado) |
| `publishing/PROMPT-CAPA.md` | Prompt usado para gerar a capa |
| `publishing/upload-config.json` | Campos da Steam (descrição em inglês), lidos pelo PugModUploader |
| `publishing/description-pt-BR.txt` | Descrição em português, enviada como tradução da Steam |
| `publishing/change-note.txt` | Nota de atualização da versão (aba "Notas de alteração" da Steam). O `upload-steam.ps1` envia depois de cada upload |

---

## Steam Workshop
| Campo | Valor |
|---|---|
| Title | `Target Keeper` |
| Description | a do `upload-config.json`, já formatada para a Steam |
| Preview | `publishing/cover.jpg` |
| Tags | `Script`, `Quality of Life`, `1.3.1` |
| Visibility | `Private` no primeiro envio; mude para `Public` depois de testar a versão baixada |

### Passo a passo
1. Deixe a Steam aberta e logada na conta que tem Core Keeper.
2. Baixe `PugModUploader.exe` e `steam_api64.dll` de
   https://github.com/Pugstorm/CoreKeeperModSDK/tree/main/PugModUploader/dist/win
   e coloque os dois na mesma pasta (não commite).
3. Na raiz do repositório, rode:
   ```powershell
   .\tools\upload-steam.ps1 -UploaderDir "<pasta do PugModUploader>"
   ```
4. Se der certo, aparece `SUCCESS_FILE_ID:<número>`. Guarde o número e troque `"FileId": 0` por ele no `upload-config.json`. Sem isso, o próximo envio cria um item novo.
5. Abra a página do item, aceite o acordo do Workshop se pedir, inscreva-se, abra o jogo e teste.
   > Já enviado em 07/12/2026: item **3852530040** (Private), gravado no config. Página: https://steamcommunity.com/sharedfiles/filedetails/?id=3852530040
6. Funcionando, mude `"Visibility"` para `"Public"` e envie de novo. Coloque o link da Steam no README e no mod.io.

**Nota de atualização:** a cada envio, reescreva `publishing/change-note.txt` com o que mudou nesta versão (Novo / Corrigido / Alterado) e o que continua igual. O uploader oficial não envia nota, então o `upload-steam.ps1` chama a ferramenta `SteamWorkshopTranslate` logo depois. Para mandar só a nota:
```powershell
dotnet run --project tools/SteamWorkshopTranslate -- 3852530040 note core-keeper-auto-target/publishing/change-note.txt
```

Não redirecione a saída do uploader com `2>&1`: o PowerShell 5 trata a primeira linha dele no stderr como erro e para o script.

**Descrição em português (tradução da Steam):** os envios do uploader não mexem na tradução. Com a Steam aberta, na raiz `C:\dev\core-keeper-mod`:
```powershell
dotnet run --project tools/SteamWorkshopTranslate -- 3852530040 brazilian "Target Keeper - Mira automática" core-keeper-auto-target/publishing/description-pt-BR.txt
```
Ao mudar a descrição em inglês, atualize também o `description-pt-BR.txt` (em português natural, não tradução literal) e rode o comando de novo.

---

## mod.io
Endereço: https://mod.io/g/corekeeper/m/add

### Passo 1: Mod profile
| Campo | Valor |
|---|---|
| Mod name | `Target Keeper` |
| Mod listing image | `publishing/cover.jpg` |
| Profile URL | `https://mod.io/g/corekeeper/m/target-keeper` |
| Game Version | **1.3.1** |
| Type | **Quality of Life** |
| Application Type | **Client** (só quem quer a mira precisa do mod) |
| Access Type | **Script** (não use "Elevated Access") |
| Mod visibility | **Private** até testar a versão baixada; depois Public |

**Summary** (cole como está):

```
Smart auto-aim and target lock for mouse and controller. Aims at hostile enemies only (no pets, farm animals or mounts), ignores enemies behind walls, prioritizes whoever is attacking you and leads fast targets with bows and guns. Fully client-side.
```

**Description**: use o texto do campo `Description` do `upload-config.json`, trocando as marcações da Steam por texto simples (`[h2]título[/h2]` vira título; `[*]` vira `- `; `[i]x[/i]` vira `x`; os links viram o endereço).

### Passo 4: Upload file(s)
| Campo | Valor |
|---|---|
| Arquivo | `dist/TargetKeeper-1.0.zip` (o `ModManifest.json` fica na raiz do zip) |
| Version | `1.0` |
| Changelog | a seção da versão no `CHANGELOG.md` |

---

## A cada atualização do jogo ou do mod
1. Teste o mod na versão nova do jogo.
2. Tag da versão nova: em `Tags` no `upload-config.json` e reenvie; no mod.io, marque em Game Version.
3. Mudou o código: aumente `version` no `mod/ModManifest.json`, escreva a versão no `CHANGELOG.md`, gere zip novo, envie e dê push no GitHub.

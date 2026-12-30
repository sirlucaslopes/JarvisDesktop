# JarvisDesktop: painel no fundo da tela

Um painel animado, estilo HUD, na tela principal (lado direito). Ele fica no fundo, atrás das suas janelas, e vem para a frente quando você mostra a área de trabalho (Win+D ou o canto da barra de tarefas). Mostra ao vivo:

- **CPU, RAM, GPU** (GTX 1650 e Iris Xe, cada uma com a sua memória), **disco** (tempo ativo, leitura/gravação, espaço no C:) e **rede**.
  Os contadores são os mesmos do Gerenciador de Tarefas.
- **Áudio**: o dispositivo de saída em uso, o volume (ou MUDO), barras com o som que está tocando, e se o **microfone** ou a **câmera** estão em uso e por qual programa.
- **Claude Code**: sessões abertas agora e quais estão trabalhando, conversas com atividade hoje, respostas e tokens gerados nas últimas 5 h e no dia.
  Tudo vem dos arquivos locais em `%USERPROFILE%\.claude`.
  **O percentual do limite (janela de 5 h e semanal) não fica salvo no PC**: só aparece em claude.ai › Configurações › Uso. Por isso o painel não mostra esse número (e não inventa).

É um programa só (`bin\JarvisDesktop.exe`), feito em C# e compilado com o compilador que já vem no Windows. Não instala nada e não muda nenhuma configuração do Windows: o papel de parede original continua lá e volta a aparecer quando o painel é desligado.

## Ligar

Dê dois cliques em `bin\JarvisDesktop.exe` (ou rode `iniciar.cmd`). Aparece um ícone redondo na bandeja, perto do relógio.

Para ligar junto com o Windows, ponha um atalho do `bin\JarvisDesktop.exe` na pasta que abre com **Win+R → `shell:startup`**.

## Desligar

Clique com o botão direito no ícone da bandeja → **Desligar o painel** (ou rode `parar.cmd`).

## Mudar

Edite o `bin\config.txt` (bandeja → **Abrir config.txt**) e depois use bandeja → **Recarregar**:

| opção | o que faz |
|---|---|
| `modo=widget` | (padrão) a coluna de cartões à direita, no fundo; aparece na frente com Win+D |
| `modo=papel` | tela inteira atrás dos ícones, com o núcleo de anéis. **Não aparece no seu Windows** (build 26300, versão de testes): ele não mostra janelas de outros programas dentro da área de trabalho. Fica para quando o Windows voltar a permitir. |
| `fps=6` | quadros por segundo da animação (1 a 30). Menos fica mais leve. Os números atualizam 1 vez por segundo. |
| `cor=#00E5FF` | cor principal |
| `claude=0` | esconde o cartão do Claude e não lê os arquivos dele |

Para mudar o desenho, edite os arquivos em `src\` e rode `build.cmd`. Antes, desligue o painel, porque o .exe em uso não pode ser substituído.
Para ver o visual sem mexer na tela: `bin\JarvisDesktop.exe --foto teste.png`.

## Consumo

- Com uma janela maximizada por cima (o normal enquanto você trabalha), a animação para: ~0,2% de CPU do PC e ~50 MB de RAM.
- Com a área de trabalho à mostra: um quadro leva ~15–30 ms; a 6 fps, isso dá ~1–2% do PC.
- Com o PC muito carregado (Gradle), ele pode levar até ~1 minuto para aparecer ao ligar: roda com prioridade baixa de propósito.
- Ao ligar, ele lê de uma vez o histórico do Claude do dia (alguns segundos, em prioridade mínima). Depois lê só o que mudou, 1 vez por minuto.
- O processo roda com prioridade "abaixo do normal", então uma compilação do Gradle sempre passa na frente.

## Arquivos

- `src\Native.cs`: chamadas do Windows (contadores de desempenho, nomes das GPUs, áudio, janela atrás dos ícones)
- `src\Sensors.cs`: coleta dos números
- `src\ClaudeStats.cs`: leitura dos registros do Claude Code
- `src\Hud.cs`: desenho e janela
- `src\Program.cs`: ícone da bandeja, recarregar, modo `--foto`
- Se der erro, ele fica anotado em `bin\erros.log`.

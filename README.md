# JarvisDesktop

Painel de monitoramento para a área de trabalho do Windows, no estilo de um HUD futurista: números ao vivo do computador, do áudio e do uso do Claude Code, num único `.exe` leve.

<p align="center"><img src="docs/painel.png" alt="Painel JarvisDesktop" width="480"></p>

## O que ele mostra

- **CPU e RAM**: uso atual, com histórico.
- **GPU**: cada placa separada (por exemplo, NVIDIA dedicada e Intel integrada), com uso e memória.
- **Disco**: tempo ativo, leitura/gravação e espaço livre no C:.
- **Rede**: download e upload do adaptador em uso, com gráfico.
- **Áudio**: o dispositivo de saída, o volume (ou MUDO), barras com o som que está tocando, e se o **microfone** ou a **câmera** estão em uso e por qual programa.
- **Claude Code**: sessões abertas e quantas estão trabalhando, conversas do dia, respostas e tokens gerados nas últimas 5 h e no dia.
  Esses dados vêm só dos arquivos locais em `%USERPROFILE%\.claude`. O percentual do limite (janela de 5 h e semanal) não fica salvo no PC, então o painel não mostra esse número (ele está em claude.ai › Configurações › Uso).

Os números de CPU, RAM, GPU, disco e rede vêm dos mesmos contadores que o Gerenciador de Tarefas usa.

## Requisitos

- Windows 10 ou 11 (64 bits).
- Nada para instalar: usa o .NET Framework 4, que já vem no Windows.
- Não muda nenhuma configuração do Windows; o papel de parede continua o mesmo.

## Como usar

**Ligar:** baixe o `JarvisDesktop.exe` da [release](../../releases) (ou compile, veja abaixo) e dê dois cliques. Aparece um ícone redondo na bandeja, perto do relógio.
O painel fica no lado direito da tela principal, atrás das janelas, e vem para a frente quando você mostra a área de trabalho (Win+D).

**Desligar:** botão direito no ícone da bandeja → **Desligar o painel** (ou rode `parar.cmd`).

**Ligar junto com o Windows:** ponha um atalho do `JarvisDesktop.exe` na pasta que abre com Win+R → `shell:startup`.

## Configurar

O `config.txt` fica ao lado do `.exe`. Para editar, use bandeja → **Abrir config.txt**; depois, bandeja → **Recarregar**.

| opção | o que faz |
|---|---|
| `modo=widget` | (padrão) coluna de cartões à direita, no fundo; vem para a frente com Win+D |
| `modo=papel` | tela inteira atrás dos ícones, com um núcleo de anéis no centro. Em algumas versões de testes do Windows 11 (por exemplo, a build 26300) as janelas atrás dos ícones não aparecem; nesse caso, use `widget`. |
| `fps=6` | quadros por segundo da animação (1 a 30). Os números atualizam 1 vez por segundo. |
| `cor=#00E5FF` | cor principal |
| `claude=0` | esconde o cartão do Claude e não lê os arquivos dele |

## Compilar

```
build.cmd
```

O script usa o compilador C# que já vem no Windows (`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`) e gera `bin\JarvisDesktop.exe` e `bin\config.txt`. Desligue o painel antes, porque um `.exe` em uso não pode ser substituído.

Para ver o visual sem mexer na tela: `bin\JarvisDesktop.exe --foto teste.png`. Acrescente `--demo` para trocar os nomes (computador, aparelhos e sessões) por nomes genéricos, como no print acima.

## Consumo

- Enquanto uma janela maximizada cobre a tela, a animação para: ~0,2% de CPU e ~50 MB de RAM.
- Com a área de trabalho à mostra, a 6 fps: ~1–2% de CPU.
- Roda com prioridade "abaixo do normal", então compilações e jogos passam na frente.
- O histórico do Claude é lido uma vez ao ligar. Depois disso, ele lê só o que mudou, 1 vez por minuto.

## Código

| arquivo | conteúdo |
|---|---|
| `src/Native.cs` | chamadas do Windows: contadores de desempenho (PDH), nomes das GPUs (DXGI), áudio (Core Audio), janela na área de trabalho |
| `src/Sensors.cs` | coleta dos números |
| `src/ClaudeStats.cs` | leitura dos registros locais do Claude Code |
| `src/Hud.cs` | desenho e janela |
| `src/Program.cs` | ícone da bandeja, recarregar, modo `--foto` |

Se algo der errado, o erro fica anotado em `erros.log`, ao lado do `.exe`.

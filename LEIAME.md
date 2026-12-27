# xXDyballaXx

Otimizador para Windows 11. Criado por xXDyballaXx.

## Como abrir

1. Baixe o `xXDyballaXx.exe` na página de Releases do GitHub (ou use o da pasta `publicado`, se você compilou) e dê dois cliques nele. Não é preciso instalar nada.
2. O Windows pode mostrar um aviso azul (SmartScreen), porque o programa não tem assinatura digital paga. Clique em **Mais informações** e depois em **Executar assim mesmo**.
3. O aplicativo abre sem privilégios. O Windows só pede permissão de administrador nas ações que precisam dela.

**Quer experimentar sem risco?** Na tela **Sobre**, clique em **Abrir em simulação**. Uma faixa amarela aparece no topo e nada é alterado de verdade.

## Por onde começar

1. **Início**: feche os programas que não usa e clique em **Medir agora como "antes"**.
2. **Manutenção**: crie um ponto de restauração.
3. **Desempenho**, **Privacidade** e **Inicialização**: escolha as opções e clique em **Revisar e aplicar**. Nada muda antes de você confirmar a lista.
4. **Limpeza** e **Aplicativos**: marque só o que quiser apagar ou remover.
5. Reinicie o PC, abra os mesmos programas de antes e clique em **Medir agora como "depois"**.

## Modo Jogo

1. Escolha o `.exe` do jogo ou, com o jogo aberto, clique em **Este é o jogo**.
2. Marque os programas que devem fechar e salve seu trabalho.
3. Clique em **ATIVAR MODO JOGO**, abra o jogo normalmente e deixe o aplicativo minimizado.

Quando o jogo fecha, os ajustes voltam e os programas são reabertos. Se o PC desligar no meio, a restauração acontece na próxima vez que você abrir o aplicativo.

Escolha o `.exe` do jogo, não o do launcher. Se escolher o launcher, a restauração só acontece quando ele fechar.

## Como desfazer

Na tela **Histórico**, use **Desfazer** em uma mudança ou **Desfazer todas**.

Não podem ser desfeitos por ali:
- arquivos limpos, que não voltam;
- aplicativos removidos, que precisam ser instalados de novo;
- reparos do SFC e do DISM.

## Bom saber

- Os ganhos dependem do PC. O aplicativo mostra só números medidos e não promete FPS.
- O "Tempo de inicialização" aparece como "não disponível" quando o Windows não registrou essa medida.
- O aplicativo não envia dados para a internet. Só a opção **Reparar a imagem do Windows (DISM)** pode fazer o próprio Windows baixar arquivos da Microsoft.
- Histórico, medições e preferências ficam em `%LOCALAPPDATA%\xXDyballaXx`. Não apague essa pasta se ainda quiser desfazer mudanças.

## Para programar

Requer o SDK do .NET 10. Abra `xXDyballaXx.sln` no Visual Studio ou a pasta no VS Code.

```powershell
dotnet run --project src/xXDyballaXx.App              # abre em simulação (padrão no desenvolvimento)
dotnet run --project src/xXDyballaXx.App -- --real    # vale de verdade
dotnet test                                           # testes automáticos
dotnet publish src/xXDyballaXx.App -p:PublishProfile=exe   # gera publicado\xXDyballaXx.exe
```

- `src/xXDyballaXx.App`: interface (WPF, MVVM)
- `src/xXDyballaXx.Core`: lógica
- `tests/xXDyballaXx.Tests`: testes com pastas temporárias e registro simulado

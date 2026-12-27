<div align="center">

<img src="docs/logo.png" width="150" alt="Logotipo XD em neon">

# xXDyballaXx

**Otimizador para Windows 11 focado em jogos, sem promessas falsas e com botão de desfazer.**

Windows 11 (64 bits) • C# / WPF • .NET 10 LTS • Interface em português do Brasil

Criado por xXDyballaXx

</div>

![Tela de Desempenho](docs/desempenho.png)

## Sobre o projeto

O xXDyballaXx reúne limpeza, ajustes de desempenho, privacidade e manutenção em um só aplicativo. Ele mostra o estado atual de cada opção, explica o que ela faz, qual é o ganho esperado e o risco, e só muda algo depois que você vê a lista e confirma.

Ele não inclui limpeza de registro, "liberador de memória RAM", overclock nem ajustes sem comprovação. Também não inventa porcentagens de ganho: só mostra números medidos no seu PC.

## Download

1. Baixe o `xXDyballaXx.exe` na página de **[Releases](../../releases/latest)**.
2. Dê dois cliques para abrir. Não é preciso instalar o .NET nem o aplicativo.

> [!NOTE]
> O arquivo não tem assinatura digital, então o SmartScreen pode exibir um aviso. Para continuar, clique em **Mais informações** e em **Executar assim mesmo**. Se preferir, confira o SHA-256 informado na Release ou [compile você mesmo](#compilar-o-projeto).

**Requisitos:** Windows 11 de 64 bits. A permissão de administrador é pedida só nas ações que precisam dela.

## O que ele faz

| Tela | Recursos |
|---|---|
| **Início** | Resumo do hardware, uso de CPU, memória e disco em tempo real, recomendações e medição antes e depois |
| **Limpeza** | Temporários, cache do Edge, Brave, Chrome e Firefox, Windows Update, miniaturas, relatórios de erro, Lixeira e cache de shaders, com o tamanho de cada item |
| **Aplicativos** | Lista os apps instalados, destaca os dispensáveis e remove só os que você marcar |
| **Inicialização** | Ativa e desativa o que abre com o Windows, sem apagar as entradas |
| **Desempenho** | Plano de energia, Modo de Jogo, agendamento de GPU, efeitos visuais, gravação do Xbox, apps em segundo plano e taxa de atualização do monitor |
| **Modo Jogo** | Perfil temporário que fecha os programas escolhidos e restaura tudo ao sair do jogo |
| **Privacidade** | Anúncios, sugestões, widgets e dados de diagnóstico opcionais |
| **Manutenção** | SFC, DISM, TRIM em SSD, desfragmentação só em HD e ponto de restauração |
| **Histórico** | Tudo que foi alterado, com botões para desfazer uma mudança ou todas |

![Tela de Privacidade](docs/privacidade.png)

![Tela de Manutenção](docs/manutencao.png)

## Como usar

1. Em **Sobre**, clique em **Abrir em simulação** para experimentar sem alterar nada.
2. No modo normal, abra **Início** e clique em **Medir agora como "antes"**.
3. Em **Manutenção**, crie um ponto de restauração.
4. Escolha as opções nas outras telas e clique em **Revisar e aplicar**.
5. Reinicie o PC, abra os mesmos programas e clique em **Medir agora como "depois"**.

### Modo Jogo

1. Escolha o `.exe` do jogo (não o do launcher) ou, com ele aberto, clique em **Este é o jogo**.
2. Marque os programas que devem fechar e salve seu trabalho.
3. Clique em **ATIVAR MODO JOGO**, abra o jogo e deixe o aplicativo minimizado.

Ao sair do jogo, os ajustes voltam e os programas fechados são reabertos. Se o aplicativo for interrompido, a restauração acontece na próxima abertura.

## Segurança

- **Confirmação e registro:** nada muda sem confirmação, e o valor original é salvo antes de cada ajuste.
- **Proteções do Windows:** antivírus, firewall, Windows Update, UAC e arquivo de paginação não são desativados. A Integridade de Memória (VBS) é apenas informada.
- **Administrador sob demanda:** um processo auxiliar executa uma única ação e só aceita itens de uma lista fechada.
- **Limpeza restrita:** funciona só em pastas permitidas, não segue links simbólicos nem junctions e ignora arquivos em uso.
- **Dados pessoais:** senhas, cookies, histórico de navegação e Downloads não fazem parte da limpeza.
- **Apps protegidos:** Microsoft Store, Segurança do Windows, drivers e componentes do sistema não podem ser removidos pelo aplicativo.
- **Sem envio de dados:** o aplicativo não envia nada para a internet. O reparo do DISM pode fazer o próprio Windows baixar arquivos da Microsoft.

### O que não pode ser desfeito

Arquivos limpos não voltam, e apps removidos precisam ser instalados de novo. Reparos do SFC e do DISM também não são revertidos pelo Histórico.

O histórico, as medições e as preferências ficam em `%LOCALAPPDATA%\xXDyballaXx`. Se apagar essa pasta, você perde a opção de desfazer.

## Estado do projeto

Esta é a primeira versão. Teste primeiro em simulação e crie um ponto de restauração.

**Já verificado**
- 80 testes automáticos, com pastas temporárias e registro simulado.
- Fluxos principais em simulação: limpeza, remoção, privacidade, manutenção, Modo Jogo e desfazer.
- Abertura do executável final em um PC com Windows 11.

**Ainda não verificado em uso real**
- Limpeza, remoção de apps, SFC, DISM, TRIM e ponto de restauração.
- Pedido de administrador (UAC) de ponta a ponta.
- Modo Jogo com um jogo de verdade.
- HD mecânico, Chrome, Firefox e variedade de computadores.
- Ganho de FPS: nenhum foi medido, portanto nenhum é prometido.

## Compilar o projeto

Instale o [SDK do .NET 10](https://dotnet.microsoft.com/download) e execute na pasta do projeto:

```powershell
# Abre em simulação, que é o padrão no desenvolvimento
dotnet run --project src/xXDyballaXx.App

# Abre no modo real
dotnet run --project src/xXDyballaXx.App -- --real

# Executa os testes
dotnet test

# Gera publicado\xXDyballaXx.exe, sem depender do .NET instalado
dotnet publish src/xXDyballaXx.App -p:PublishProfile=exe
```

Você também pode abrir `xXDyballaXx.sln` no Visual Studio ou a pasta no VS Code.

### Estrutura

```text
src/xXDyballaXx.App      Interface WPF no padrão MVVM
src/xXDyballaXx.Core     Lógica, regras de segurança e acesso ao Windows
tests/xXDyballaXx.Tests  Testes automáticos
docs/                    Imagens deste README
LEIAME.md                Guia rápido de uso
```

**Bibliotecas:** CommunityToolkit.Mvvm, System.Management, System.Diagnostics.EventLog e xUnit (testes).

## Problemas e sugestões

Abra uma [issue](../../issues) com a versão do Windows, a tela usada, o que você esperava e o que aconteceu. Antes de enviar imagens, esconda dados pessoais, como o seu nome de usuário.

## Licença

Distribuído sob a [licença MIT](LICENSE). Você pode usar, modificar e redistribuir, desde que mantenha o aviso de direitos autorais de xXDyballaXx.

## Aviso

Use por sua conta e risco. Este projeto não tem vínculo com Microsoft, AMD, NVIDIA, Valve ou outras empresas citadas.

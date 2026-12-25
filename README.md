# Pulso

**A saúde do seu PC numa tela só.** Leve, visual e em português.

![Pulso em funcionamento](docs/pulso.gif)

<sub>O GIF usa um computador de exemplo.</sub>

## O que ele mostra

- **Um desenho do seu computador:** processador, memória, placa de vídeo, discos e placa-mãe. Clique numa peça para ver os detalhes.
- **Cores que explicam:** verde está bom, amarelo pede atenção, vermelho está alto. Cada temperatura tem uma régua com as faixas.
- **Um veredito honesto:** o que não pôde ser medido aparece como "não verificado", nunca como "tudo certo".
- **Avisos com o que fazer:** disco com setores defeituosos, SSD no fim da vida, pouco espaço, desligamentos inesperados, Windows sem atualizar.
- **Botão "Já vi":** esconde um aviso até ele acontecer de novo.
- **Registro de picos:** a maior temperatura de cada peça, quando foi e quantas vezes passou para o amarelo ou o vermelho (hoje, 7 ou 30 dias).
- **Vigia sem atrapalhar:** o X esconde o Pulso ao lado do relógio (botão direito > Sair para fechar), e há um botão para iniciar com o Windows.
- **Quem está pesando:** os programas que mais usam processador e memória.
- Tema claro e escuro (`Ctrl+T`).

## Leve de verdade

C# e WPF, sem navegador embutido. No PC em que foi feito: cerca de **25 MB** de memória e **0,5%** do processador aberto, e cerca de **3 MB** minimizado.

## Como instalar

Precisa do Windows 10 ou 11 de 64 bits. O compilador usado já vem no Windows. Baixe o código (**Code > Download ZIP**), extraia e, num PowerShell dentro da pasta:

```powershell
powershell -ExecutionPolicy Bypass -File .\baixar.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File .\compilar.ps1
```

Só isso já basta para usar `app\Pulso.exe`.

Para a instalação completa (temperatura do processador, ventoinhas e atalho), rode num PowerShell **como administrador**:

```powershell
powershell -ExecutionPolicy Bypass -File .\instalar.ps1
```

## O que precisa de quê

| Informação | Precisa de |
|---|---|
| Uso, memória, espaço em disco, histórico de erros | nada |
| Temperatura e ventoinha da placa de vídeo | placa AMD |
| Vida útil, setores e temperatura de discos SATA | administrador |
| Temperatura do processador e ventoinhas | administrador e o driver [PawnIO](https://pawnio.eu) |

## Antes de instalar, saiba

- O `instalar.ps1` instala o **PawnIO**, um driver de sensores de terceiros. Alguns anticheats podem implicar com ele (o FACEIT já o bloqueou). Se um jogo não abrir, desinstale o PawnIO; o resto do Pulso continua funcionando.
- O Windows pede permissão a cada abertura. A opção `-SemPedirPermissao` tira essa pergunta criando uma tarefa agendada, mas **um programa malicioso na sua conta poderia usar essa tarefa para virar administrador**. Use só se aceitar esse risco.
- O Pulso não testa os chips de memória nem mede fonte e tensões, e nenhum programa garante que um disco não vai falhar. Mantenha backup.
- SMART de discos NVMe ainda não é lido.
- As faixas de cor são referências gerais, não limites oficiais de cada fabricante.

## Desinstalar

Desinstale "PawnIO" em Aplicativos, apague `C:\Program Files\Pulso` e o atalho. Se criou a tarefa, rode como administrador `Unregister-ScheduledTask Pulso`.

## Para quem for mexer

`src/` tem o código. `Pulso.exe --teste saida.txt` roda os testes das regras e `--diag saida.txt` lista todas as leituras.

Usa [LibreHardwareMonitorLib](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor) (MPL-2.0) e [PawnIO](https://github.com/namazso/PawnIO.Setup), baixados das fontes oficiais pelo `baixar.ps1` e não incluídos aqui.

## Licença

[MIT](LICENSE). As bibliotecas e o driver baixados mantêm as licenças deles.

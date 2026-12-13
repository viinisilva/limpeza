<div align="center">

<img src="ui/logo.png" width="112" alt="Logo da Limpeza">

# Limpeza

**Libere espaço no disco e deixe o PC mais leve para jogar, sem medo.**

![Windows](https://img.shields.io/badge/Windows-10%20e%2011-087f7b?style=flat-square)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204-087f7b?style=flat-square)
![Dependências](https://img.shields.io/badge/depend%C3%AAncias-nenhuma-087f7b?style=flat-square)

<br>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="docs/imagens/inicio-escuro.png">
  <img src="docs/imagens/inicio.png" width="860" alt="Tela inicial: um anel mostra o que ocupa o disco, com sugestões para liberar espaço">
</picture>

<sub>As imagens usam dados de exemplo.</sub>

</div>

<br>

A Limpeza é um programa para Windows que varre o disco toda vez que abre e mostra, em português claro, para onde foi o espaço. Ela separa o que pode sair sem risco do que só você pode decidir, e nunca apaga nada sem confirmação. Na tela **Otimizar**, faz de graça o que os pacotes de otimização cobram, só com o que foi medido, e com botão de desfazer.

## O que ela faz

| Tela | Para que serve |
|---|---|
| **Início** | Mostra o espaço livre, o que ocupa o disco e o que fazer primeiro |
| **Limpar lixo** | Apaga temporários, versões antigas do Roblox e caches de navegadores, Discord, Steam, Spotify, VS Code, vídeo e ferramentas de programação |
| **Otimizar** | Diz o que segura o desempenho do PC, liga ajustes para jogos e Windows, controla o que abre junto e mede o FPS antes e depois |
| **Arquivos grandes** | Lista seus arquivos com mais de 100 MB |
| **Duplicados** | Acha arquivos idênticos e marca só as cópias extras |
| **Projetos parados** | Encontra projetos de programação sem mudanças há mais de 60 dias e apaga só `node_modules` e `.next` |
| **Jogos e programas** | Ordena por tamanho e abre a desinstalação da Steam ou do Windows |
| **Explorar pastas** | Deixa entrar nas pastas e ver o que pesa em cada uma |
| **Histórico** | Guarda o que você limpou e quais pastas mudaram de tamanho |

<table>
  <tr>
    <td width="50%"><img src="docs/imagens/limpar.png" alt="Tela Limpar lixo, com a lista de caches e o botão de limpar"></td>
    <td width="50%"><img src="docs/imagens/duplicados.png" alt="Tela Duplicados, com os arquivos iguais agrupados"></td>
  </tr>
  <tr>
    <td align="center"><b>Limpar lixo</b></td>
    <td align="center"><b>Duplicados</b></td>
  </tr>
</table>

<div align="center">
<img src="docs/imagens/explorar.png" width="860" alt="Tela Explorar pastas, com nomes de pastas explicados e cadeado no que não deve ser apagado">
<br><b>Explorar pastas</b>
</div>

## Otimizar

<div align="center">
<img src="docs/imagens/otimizar.png" width="860" alt="Tela Otimizar, com o diagnóstico do PC, a comparação de FPS e os ajustes">
</div>

- **Primeiro, o que pesa mais.** Avisa quando a memória está abaixo da velocidade vendida, quando o monitor não está na taxa máxima, quando há um pente só, quando o driver está velho ou quando o cabo está na placa-mãe.
- **Cada ajuste diz quanto rende.** Inclusive quando a resposta é "quase nada". Somados, os ajustes do Windows renderam cerca de 8% em [um teste independente](https://www.youtube.com/watch?v=QWzail3qsX0), e não os 500% dos anúncios.
- **Tudo pode ser desfeito.** O valor de antes fica guardado em `dados/ajustes.json`, antes de qualquer mudança. Desfazer devolve exatamente o que estava lá, sem mexer no que você mudou depois.
- **Percebe quando o Windows volta atrás.** Se uma atualização desfizer um ajuste, a tela inicial avisa.
- **Você confere no seu PC.** Meça o FPS de um jogo em DirectX, ligue os ajustes e meça de novo. O programa só conta os quadros que o Windows recebe e não entra no jogo.

O que ele não faz, de propósito: desligar antivírus, integridade da memória ou atualizações, apagar registros do Windows, mexer na memória virtual e vender ajuste de "ping". Ou não rendeu nada quando alguém mediu, ou deixa o PC menos seguro.

## Segurança

- **Sempre pergunta antes.** A confirmação mostra o que vai sair.
- **Seus arquivos vão para a Lixeira.** Só são apagados de vez temporários, caches, versões antigas do Roblox e o que um projeto parado consegue gerar de novo.
- **O que é do sistema fica trancado.** Na dúvida, o programa trata a pasta como "não mexer".
- **Seu código fica.** De um projeto parado saem só `node_modules` e `.next`. Com pnpm ou bun sai só `.next`, porque a `node_modules` deles é compartilhada e apagar não devolve o espaço.
- **Uma cópia sempre fica.** Ele se recusa a apagar todas as cópias de um arquivo duplicado.
- **Administrador só quando precisa.** Os ajustes que valem para o computador todo abrem o pedido do Windows, e só uma lista fechada de ajustes pode ser feita por ali.
- **Nada sai do computador.** Sem conta, sem internet e sem coleta de dados.

## Como instalar

Você precisa do Windows 10 ou 11 de 64 bits e do Microsoft Edge. O compilador já vem com o Windows.

1. Baixe o projeto em **Code**, depois **Download ZIP**, e extraia em uma pasta definitiva.
2. Abra o PowerShell nessa pasta e rode:

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1
```

Isso cria o `Limpeza.exe` e um atalho na área de trabalho. Para deixar na barra de tarefas, abra o programa, clique com o botão direito no ícone e escolha **Fixar na barra de tarefas**.

## Como funciona

O `Limpeza.exe` varre o disco e abre a interface em uma janela do Edge. Os dois conversam por um endereço que só existe dentro do seu computador (`127.0.0.1`), protegido por uma senha nova a cada abertura. Quando a janela fecha, o programa encerra.

```text
src/      motor em C#: varredura, regras de segurança, limpeza e ajustes
ui/       interface em HTML, CSS e JavaScript, embutida no executável
tests/    testes automáticos
logo.ps1  desenha a logo e o ícone
```

Para rodar os testes:

```powershell
powershell -ExecutionPolicy Bypass -File .\test.ps1
```

Eles só apagam arquivos em pastas falsas, criadas na hora, e testam os ajustes em um pedaço falso do registro. Cada rodada deixa um arquivo minúsculo chamado `limpeza-teste.txt` na Lixeira, para provar que o envio funciona.

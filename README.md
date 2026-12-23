# Gravador de Clipes

Gravador de áudio para Windows, feito para quem joga audiogames com leitor de tela. Tudo funciona pelo teclado.

## O que faz

- Grava o som do computador, ou só o do jogo que estiver na frente, com ou sem a voz do NVDA.
- Grava o microfone junto com o jogo ou em arquivo separado.
- Para sozinho no tempo escolhido e avisa 5 segundos antes do fim.
- Salva em MP3 ou WAV, com o nome do jogo no arquivo.
- Marca momentos durante a gravação.
- Corta clipes e junta os melhores momentos.
- Cria vídeos com título, deitados ou em pé.
- Tem um mini editor com vídeo de abertura, narração e música.

Só grava quando você manda. Existe uma opção, desligada de fábrica, para guardar sempre os últimos minutos.

## Requisitos

Windows 11 de 64 bits. Não precisa instalar nada: o programa usa o .NET Framework 4.8 e os codificadores que já vêm no Windows.

## Como compilar

Execute `compilar.bat`. Ele usa o compilador C# do próprio Windows e cria `GravadorDeClipes.exe` na mesma pasta.

## Teclas

Em qualquer lugar, com o programa aberto (podem ser trocadas nas configurações):

- Ctrl+Alt+G: gravar; de novo, parar e salvar.
- Ctrl+Alt+V: mostrar a janela.
- Ctrl+Alt+P: marcar um momento durante a gravação.

Na lista de clipes:

- Enter ou Espaço: tocar ou pausar.
- Setas esquerda e direita: voltar ou avançar 5 segundos.
- N e P: próxima marca e marca anterior.
- M: memorizar onde o corte começa. Parar com Espaço marca o fim.
- Ctrl+T: ouvir o trecho. Ctrl+S: salvar o trecho como novo clipe.
- B: pôr ou tirar dos melhores momentos. Ctrl+B: juntar.
- E: mini editor.
- V: salvar como vídeo com título.
- Ctrl+Shift+C: copiar o último vídeo.
- Ctrl+C: copiar o arquivo. F2: renomear. Delete: mandar para a Lixeira.

Outras:

- Alt: menus. Ctrl+P: configurações. F1: ajuda.
- Esc: esconder a janela. Alt+F4: fechar o programa.

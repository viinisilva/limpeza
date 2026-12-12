'use strict';

// Traduz nomes técnicos do Windows para português claro.
// Cada regra: [parte do caminho, nome amigável, explicação curta].
const FRIENDLY = [
  [/^[A-Z]:\\Windows$/i, 'Windows', 'O sistema do computador. Não apague nada aqui.'],
  [/^[A-Z]:\\pagefile\.sys$/i, 'Memória virtual', 'Arquivo que o Windows usa como memória extra.'],
  [/^[A-Z]:\\hiberfil\.sys$/i, 'Hibernação', 'Guarda o que estava aberto quando o PC hiberna.'],
  [/^[A-Z]:\\swapfile\.sys$/i, 'Memória de apoio', 'Arquivo que o Windows usa como memória extra.'],
  [/^[A-Z]:\\Users$/i, 'Usuários', 'As pastas de cada pessoa que usa o PC.'],
  [/^[A-Z]:\\Users\\[^\\]+$/i, 'Sua pasta', 'Documentos, downloads e dados dos seus programas.'],
  [/^[A-Z]:\\Program Files$/i, 'Programas instalados', 'Para tirar um programa, use Jogos e programas.'],
  [/^[A-Z]:\\Program Files \(x86\)$/i, 'Programas instalados (32 bits)', 'Para tirar um programa, use Jogos e programas.'],
  [/^[A-Z]:\\ProgramData$/i, 'Dados comuns dos programas', 'Programas guardam arquivos aqui para funcionar.'],
  [/\\AppData$/i, 'Dados dos aplicativos', 'Programas guardam arquivos aqui para funcionar.'],
  [/\\AppData\\Local\\Temp$/i, 'Arquivos temporários', 'Sobras de programas. Limpe em Limpar lixo.'],
  [/\\AppData\\Local\\Packages$/i, 'Aplicativos da Microsoft Store', 'Dados dos aplicativos baixados da loja.'],
  [/\\AppData\\Local\\Programs$/i, 'Programas só do seu usuário', 'Para tirar um programa, use Jogos e programas.'],
  [/\\AppData\\Local\\AMD$/i, 'Placa de vídeo AMD', 'Quase tudo é cache de vídeo, que sai em Limpar lixo.'],
  [/\\AppData\\Local\\npm-cache$/i, 'Cache do npm', 'Pacotes de programação. Sai em Limpar lixo.'],
  [/\\AppData\\Local\\pnpm$/i, 'Pacotes do pnpm', 'Usados pelos seus projetos de programação.'],
  [/\\AppData\\Local\\Microsoft$/i, 'Dados da Microsoft', 'Edge, Office e outros guardam arquivos aqui.'],
  [/\\Program Files \(x86\)\\Microsoft$/i, 'Programas da Microsoft', 'Edge e componentes do Windows.'],
  [/\\AppData\\Local\\Google$/i, 'Dados do Google Chrome', 'Seu perfil do navegador: senhas, histórico e extensões.'],
  [/\\AppData\\Local\\BraveSoftware$/i, 'Dados do Brave', 'Seu perfil do navegador: senhas, histórico e extensões.'],
  [/\\Downloads$/i, 'Downloads', 'O que você baixou. Abra e escolha o que não quer mais.'],
  [/\\(Documents|Documentos)$/i, 'Documentos', 'Seus documentos.'],
  [/\\Desktop$/i, 'Área de Trabalho', 'O que está na sua área de trabalho.'],
  [/\\(Pictures|Imagens)$/i, 'Imagens', 'Suas fotos e imagens.'],
  [/\\(Videos|Vídeos)$/i, 'Vídeos', 'Seus vídeos.'],
  [/\\(Music|Músicas)$/i, 'Músicas', 'Suas músicas.'],
  [/^[A-Z]:\\Users\\[^\\]+\\OneDrive$/i, 'OneDrive', 'Arquivos da nuvem. Apagar aqui também apaga lá.'],
  [/^[A-Z]:\\Users\\[^\\]+\\\.cache$/i, 'Cache de ferramentas', 'Downloads de ferramentas de programação.'],
  [/\\steamapps\\common\\[^\\]+$/i, null, 'Jogo da Steam.'],
  [/^[A-Z]:\\Riot Games\\[^\\]+$/i, null, 'Jogo da Riot.']
];
const STORE_NAMES = { WhatsAppDesktop: 'WhatsApp', MSTeams: 'Microsoft Teams' };

function friendly(row) {
  const path = row.path || '';
  for (const [rule, name, note] of FRIENDLY)
    if (rule.test(path)) return { name: name || row.name, note };
  // Aplicativos da loja: "5319275A.WhatsAppDesktop_cv1g1gvanyjgm"
  const store = /^(?:[^._]+\.)?([^_]+)_[a-z0-9]{13}$/i.exec(row.name);
  if (store) return { name: STORE_NAMES[store[1]] || store[1].replace(/([a-z])([A-Z])/g, '$1 $2'), note: 'Dados de um aplicativo da Microsoft Store.' };
  if (/^[A-Z]:\\Users\\[^\\]+\\\./i.test(path)) return { name: row.name, note: 'Configurações de um programa.' };
  if (/\\AppData\\/i.test(path)) return { name: row.name, note: 'Dados de um programa.' };
  return { name: row.name, note: '' };
}

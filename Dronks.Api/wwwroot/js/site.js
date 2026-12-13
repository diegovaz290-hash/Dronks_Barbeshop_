/* Código compartilhado pelas páginas públicas: API, cabeçalho/rodapé, logo da barbearia. */
const API = window.DRONKS_API || '';
const AV = "data:image/svg+xml;utf8," + encodeURIComponent("<svg xmlns='http://www.w3.org/2000/svg' width='320' height='320'><rect width='320' height='320' fill='#171717'/><circle cx='160' cy='124' r='56' fill='#d5a84c' opacity='.85'/><rect x='72' y='200' width='176' height='100' rx='50' fill='#d5a84c' opacity='.85'/></svg>");
const esc = s => String(s ?? '').replace(/[&<>"']/g, c => ({ '&': '&amp;', '<': '&lt;', '>': '&gt;', '"': '&quot;', "'": '&#39;' }[c]));
const money = v => 'R$ ' + Number(v).toFixed(2).replace('.', ',');
const $ = id => document.getElementById(id);
const todayStr = () => { const d = new Date(); return d.getFullYear() + '-' + String(d.getMonth() + 1).padStart(2, '0') + '-' + String(d.getDate()).padStart(2, '0'); };

async function req(path, opts = {}) {
  let r;
  try { r = await fetch(API + path, opts); }
  catch { throw Error('Sem conexão com o servidor. Confirme que a API está rodando e abra o site pelo endereço dela (ex.: http://localhost:5080).'); }
  if (!r.ok) { let t = 'Erro na requisição (' + r.status + ')'; try { t = (await r.json()).message || t; } catch {} throw Error(t); }
  return r.status === 204 ? null : r.json();
}

const LOGO_SVG = '<svg width="32" height="32" viewBox="0 0 64 64" aria-hidden="true"><path d="M10 8h22a24 24 0 1 1 0 48H10z" fill="none" stroke="#d5a84c" stroke-width="5"/><path d="M22 20h10a12 12 0 1 1 0 24H22z" fill="#d5a84c"/></svg>';

(function shell() {
  const page = document.body.dataset.page || '';
  if (location.protocol === 'file:') {
    const d = document.createElement('div');
    d.style.cssText = 'background:#5a1d1a;color:#fff;padding:14px;text-align:center;font:15px Arial';
    d.innerHTML = '⚠ Esta página foi aberta como arquivo e não consegue falar com a API. Inicie a API e abra <b>http://localhost:5080/</b> no navegador.';
    document.body.prepend(d);
  }
  const on = p => page === p ? ' class="on" aria-current="page"' : '';
  document.body.insertAdjacentHTML('afterbegin',
    `<header class="top"><a class="logo" id="shoplogo" href="index.html" aria-label="Início">${LOGO_SVG}<span>DRONKS<small>BARBESHOP</small></span></a>
     <nav aria-label="Principal"><a href="index.html"${on('home')}>Início</a><a href="servicos.html"${on('servicos')}>Serviços</a><a class="btn sm" href="agendar.html">Agendar</a></nav></header>`);
  document.body.insertAdjacentHTML('beforeend', '<footer id="shopfooter">Dronks Barbeshop • Agendamento online</footer>');
})();

async function loadShop() {
  try {
    const s = await req('/api/shop'), name = s.name || 'Dronks Barbeshop';
    $('shoplogo').innerHTML = (s.logoUrl ? `<img class="logoimg" src="${esc(s.logoUrl)}" alt="Logotipo ${esc(name)}">` : LOGO_SVG) + `<span>${esc(name.toUpperCase())}</span>`;
    document.title = document.title.replace(/^[^|]*\|/, name + ' |');
    $('shopfooter').textContent = name + ' • Agendamento online';
    const t = $('tagline'); if (t && s.tagline) t.textContent = s.tagline;
  } catch {}
}
loadShop();

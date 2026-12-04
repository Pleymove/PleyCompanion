// Génère les captures d'écran synthétiques du banc Pley Local (1280 × 800, comme les captures que PleyCompanion envoie)
// et leur vérité terrain : boîte de chaque élément marqué data-el, et la liste « accessibilité Windows » qu'en tirerait
// UI Automation (rôle, nom, centre). Lancer depuis ce dossier : node generer-ecrans.mjs
// Les interfaces imitent des applications Windows courantes sans en reprendre les logos ni les visuels.
import { createRequire } from 'node:module';
const { chromium } = createRequire(import.meta.url)('playwright'); // NODE_PATH=$(npm root -g) si Playwright est global
import { writeFileSync, mkdirSync } from 'node:fs';

const base = `
<style>
  * { box-sizing: border-box; margin: 0; padding: 0; font-family: "Segoe UI", "DejaVu Sans", Arial, sans-serif; }
  body { width: 1280px; height: 800px; background: #f3f3f3; color: #1b1b1b; font-size: 14px; overflow: hidden; }
  .bar { height: 32px; background: #e9e9e9; display: flex; align-items: center; padding: 0 12px; font-size: 12px; color: #444; }
  .btn { display: inline-flex; align-items: center; gap: 6px; padding: 6px 12px; border-radius: 4px; border: 1px solid transparent; }
  .btn.primary { background: #0f6cbd; color: white; }
  .btn.outline { border-color: #c8c8c8; background: white; }
  .ico { width: 16px; height: 16px; border-radius: 3px; background: #7a7a7a; display: inline-block; }
  .side a { display: block; padding: 8px 16px; border-radius: 4px; color: #1b1b1b; text-decoration: none; }
  .taskbar { position: absolute; bottom: 0; left: 0; right: 0; height: 48px; background: #dfe3ea; display: flex; justify-content: center; align-items: center; gap: 10px; }
  .taskbar span { width: 32px; height: 32px; border-radius: 6px; background: #b9c0cc; }
</style>`;

const taskbar = `<div class="taskbar"><span></span><span></span><span></span><span></span><span></span></div>`;

const screens = {
  explorateur: `${base}
  <div class="bar">Explorateur de fichiers — Documents</div>
  <div style="display:flex;gap:4px;padding:8px 12px;background:#fafafa;border-bottom:1px solid #ddd">
    <span class="btn primary" data-el="nouveau" data-role="bouton">＋ Nouveau</span>
    <span class="btn" data-el="couper" data-role="bouton">Couper</span>
    <span class="btn" data-el="copier" data-role="bouton">Copier</span>
    <span class="btn" data-el="coller" data-role="bouton">Coller</span>
    <span class="btn" data-el="renommer" data-role="bouton">Renommer</span>
    <span class="btn" data-el="supprimer" data-role="bouton">Supprimer</span>
    <span class="btn" data-el="trier" data-role="bouton">Trier ▾</span>
    <span class="btn" data-el="afficher" data-role="bouton">Afficher ▾</span>
    <input data-el="recherche" data-role="zone de texte" aria-label="Rechercher dans Documents" placeholder="Rechercher dans Documents" style="margin-left:auto;width:260px;padding:6px;border:1px solid #ccc;border-radius:4px">
  </div>
  <div style="display:flex;height:640px">
    <div class="side" style="width:220px;padding:8px;border-right:1px solid #ddd">
      <a data-el="accueil" data-role="élément d'arborescence">Accueil</a>
      <a data-el="bureau" data-role="élément d'arborescence">Bureau</a>
      <a data-el="telechargements" data-role="élément d'arborescence">Téléchargements</a>
      <a data-el="documents" data-role="élément d'arborescence" style="background:#dde7f3">Documents</a>
      <a data-el="images" data-role="élément d'arborescence">Images</a>
      <a data-el="musique" data-role="élément d'arborescence">Musique</a>
      <a data-el="videos" data-role="élément d'arborescence">Vidéos</a>
      <a data-el="cepc" data-role="élément d'arborescence">Ce PC</a>
    </div>
    <div style="flex:1;padding:12px">
      <div style="display:grid;grid-template-columns:2fr 1fr 1fr;gap:6px;color:#555;font-size:12px;padding:4px 8px"><b>Nom</b><b>Modifié le</b><b>Taille</b></div>
      ${['Budget 2026.xlsx|02/12/2026|48 Ko', 'Compte rendu réunion.docx|28/11/2026|22 Ko', 'Contrat fournisseur.pdf|14/11/2026|310 Ko', 'Photos séminaire|05/11/2026|—', 'Planning équipe.xlsx|30/10/2026|35 Ko']
        .map((r, i) => { const [n, d, t] = r.split('|'); return `<div data-el="fichier${i}" data-role="élément de liste" style="display:grid;grid-template-columns:2fr 1fr 1fr;gap:6px;padding:8px;border-radius:4px">${n}<span>${d}</span><span>${t}</span></div>`; }).join('')}
    </div>
  </div>${taskbar}`,

  parametres: `${base}
  <div class="bar">Paramètres</div>
  <div style="display:flex;height:720px">
    <div class="side" style="width:280px;padding:12px">
      <div style="display:flex;gap:10px;align-items:center;padding:8px 8px 16px"><span style="width:56px;height:56px;border-radius:50%;background:#9aa6b8"></span><div><b>Camille Martin</b><div style="font-size:12px;color:#666">Compte local</div></div></div>
      <input data-el="rechercher" data-role="zone de texte" aria-label="Rechercher un paramètre" placeholder="Rechercher un paramètre" style="width:100%;padding:7px;margin-bottom:10px;border:1px solid #ccc;border-radius:4px">
      <a data-el="systeme" data-role="élément de liste" style="background:#e3e3e3">Système</a>
      <a data-el="bluetooth" data-role="élément de liste">Bluetooth et appareils</a>
      <a data-el="reseau" data-role="élément de liste">Réseau et Internet</a>
      <a data-el="personnalisation" data-role="élément de liste">Personnalisation</a>
      <a data-el="applications" data-role="élément de liste">Applications</a>
      <a data-el="comptes" data-role="élément de liste">Comptes</a>
      <a data-el="heure" data-role="élément de liste">Heure et langue</a>
      <a data-el="accessibilite" data-role="élément de liste">Accessibilité</a>
      <a data-el="confidentialite" data-role="élément de liste">Confidentialité et sécurité</a>
      <a data-el="windowsupdate" data-role="élément de liste">Windows Update</a>
    </div>
    <div style="flex:1;padding:24px">
      <h1 style="font-size:28px;font-weight:600;margin-bottom:18px">Système</h1>
      ${['affichage|Affichage|Moniteurs, luminosité, éclairage nocturne', 'son|Son|Niveaux de volume, sortie, entrée', 'notifications|Notifications|Alertes des applications et du système', 'alimentation|Alimentation et batterie|Mise en veille, utilisation de la batterie', 'stockage|Stockage|Espace de stockage, lecteurs', 'apropos|À propos|Caractéristiques de l’appareil, renommer le PC']
        .map(r => { const [id, t, s] = r.split('|'); return `<div data-el="${id}" data-role="bouton" style="background:white;border-radius:6px;padding:14px 18px;margin-bottom:6px"><div style="font-weight:600">${t}</div><div style="font-size:12px;color:#666">${s}</div></div>`; }).join('')}
    </div>
  </div>${taskbar}`,

  messagerie: `${base}
  <div class="bar">Courrier — Boîte de réception</div>
  <div style="display:flex;gap:6px;padding:8px 12px;background:#fafafa;border-bottom:1px solid #ddd">
    <span class="btn primary" data-el="nouveaumessage" data-role="bouton">Nouveau message</span>
    <span class="btn" data-el="supprimer" data-role="bouton">Supprimer</span>
    <span class="btn" data-el="archiver" data-role="bouton">Archiver</span>
    <span class="btn" data-el="deplacer" data-role="bouton">Déplacer vers ▾</span>
    <span class="btn" data-el="repondre" data-role="bouton">Répondre</span>
    <span class="btn" data-el="repondretous" data-role="bouton">Répondre à tous</span>
    <span class="btn" data-el="transferer" data-role="bouton">Transférer</span>
  </div>
  <div style="display:flex;height:680px">
    <div class="side" style="width:200px;padding:8px;border-right:1px solid #ddd">
      <a data-el="reception" data-role="élément d'arborescence" style="background:#dde7f3">Boîte de réception</a>
      <a data-el="envoyes" data-role="élément d'arborescence">Éléments envoyés</a>
      <a data-el="brouillons" data-role="élément d'arborescence">Brouillons</a>
      <a data-el="indesirables" data-role="élément d'arborescence">Courrier indésirable</a>
    </div>
    <div style="width:380px;border-right:1px solid #ddd">
      ${['m0|Sophie Lambert|Réunion de jeudi|Je propose de décaler à 14 h…', 'm1|Service comptabilité|Note de frais novembre|Merci de transmettre vos justificatifs…', 'm2|Julien Morel|Présentation client|Voici la dernière version des diapositives', 'm3|Newsletter RH|Mutuelle 2027|Les nouvelles garanties entrent en vigueur…']
        .map((r, i) => { const [id, f, s, p] = r.split('|'); return `<div data-el="${id}" data-role="élément de liste" style="padding:12px;border-bottom:1px solid #eee;${i === 0 ? 'background:#e8f0fb' : ''}"><b>${f}</b><div>${s}</div><div style="font-size:12px;color:#666">${p}</div></div>`; }).join('')}
    </div>
    <div style="flex:1;padding:20px">
      <h2 style="font-size:20px;margin-bottom:6px">Réunion de jeudi</h2>
      <div style="color:#555;margin-bottom:16px">Sophie Lambert · à moi · 3 décembre 2026, 09:12</div>
      <p style="line-height:1.6">Bonjour,<br><br>Je propose de décaler notre réunion de jeudi à 14 h, en salle Garonne, parce que l’équipe projet ne sera disponible que l’après-midi. Peux-tu confirmer avant mercredi soir ?<br><br>Bonne journée,<br>Sophie</p>
      <div style="margin-top:20px;display:flex;gap:8px"><span class="btn outline" data-el="joindre" data-role="bouton">📎 Joindre un fichier</span><span class="btn outline" data-el="marquer" data-role="bouton">Marquer comme non lu</span></div>
    </div>
  </div>${taskbar}`,

  facture: `${base}
  <div class="bar">Tableur — Facture FA-2026-118.xlsx</div>
  <div style="display:flex;gap:4px;padding:6px 12px;background:#fafafa;border-bottom:1px solid #ddd">
    <span class="btn" data-el="fichier" data-role="élément de menu">Fichier</span><span class="btn" data-el="accueil" data-role="élément de menu">Accueil</span><span class="btn" data-el="insertion" data-role="élément de menu">Insertion</span><span class="btn" data-el="formules" data-role="élément de menu">Formules</span><span class="btn" data-el="donnees" data-role="élément de menu">Données</span><span class="btn" data-el="affichage" data-role="élément de menu">Affichage</span>
  </div>
  <div style="padding:24px 40px">
    <h2 style="margin-bottom:4px">Facture FA-2026-118</h2>
    <div style="color:#555;margin-bottom:14px">Client : Atelier Vernet · Date : 1er décembre 2026 · Échéance : 31 décembre 2026</div>
    <table style="border-collapse:collapse;width:900px;background:white">
      <tr style="background:#e9eef5"><th style="text-align:left;padding:8px">Désignation</th><th style="padding:8px">Quantité</th><th style="padding:8px">Prix unitaire HT</th><th style="padding:8px">Total HT</th></tr>
      ${['Maintenance annuelle|1|650,00 €|650,00 €', 'Licence logicielle|3|120,00 €|360,00 €', 'Formation (demi-journée)|1|35,50 €|35,50 €']
        .map(r => `<tr>${r.split('|').map((c, i) => `<td style="padding:8px;border-top:1px solid #eee;${i ? 'text-align:right' : ''}">${c}</td>`).join('')}</tr>`).join('')}
      <tr><td colspan="3" style="padding:8px;text-align:right">Total HT</td><td style="padding:8px;text-align:right">1 045,50 €</td></tr>
      <tr><td colspan="3" style="padding:8px;text-align:right">TVA 20 %</td><td style="padding:8px;text-align:right">209,10 €</td></tr>
      <tr style="font-weight:700"><td colspan="3" style="padding:8px;text-align:right">Total TTC</td><td data-el="totalttc" data-role="cellule" style="padding:8px;text-align:right">1 254,60 €</td></tr>
    </table>
  </div>${taskbar}`,

  cookies: `${base}
  <div class="bar">Navigateur — meteo-regions.example</div>
  <div style="padding:10px 16px;background:white;border-bottom:1px solid #ddd;display:flex;gap:10px;align-items:center"><span class="btn">←</span><span class="btn">→</span><div style="flex:1;padding:6px 12px;background:#f1f1f1;border-radius:16px" data-el="adresse" data-role="zone de texte">https://meteo-regions.example/lyon</div></div>
  <div style="padding:30px 60px;filter:blur(1px);color:#888"><h1>Météo à Lyon</h1><p>Aujourd’hui : 7 °C, nuageux. Demain : 9 °C, éclaircies.</p></div>
  <div style="position:absolute;left:240px;top:250px;width:800px;background:white;border-radius:10px;box-shadow:0 10px 40px rgba(0,0,0,.25);padding:28px">
    <h2 style="margin-bottom:10px">Nous respectons votre vie privée</h2>
    <p style="line-height:1.5;color:#333">Ce site utilise des cookies pour mesurer l’audience et personnaliser les publicités. Vous pouvez accepter, refuser ou choisir les finalités.</p>
    <div style="display:flex;gap:10px;justify-content:flex-end;margin-top:22px">
      <span class="btn outline" data-el="personnaliser" data-role="bouton">Personnaliser</span>
      <span class="btn outline" data-el="refuser" data-role="bouton">Tout refuser</span>
      <span class="btn primary" data-el="accepter" data-role="bouton">Tout accepter</span>
    </div>
  </div>${taskbar}`,

  traitement: `${base}
  <div class="bar">Traitement de texte — Rapport annuel.docx</div>
  <div style="display:flex;gap:2px;padding:6px 12px;background:#2b579a;color:white">
    ${['fichier|Fichier', 'accueil|Accueil', 'insertion|Insertion', 'dessin|Dessin', 'miseenpage|Mise en page', 'references|Références', 'revision|Révision', 'affichage|Affichage']
      .map(r => { const [id, t] = r.split('|'); return `<span class="btn" data-el="${id}" data-role="onglet" style="color:white">${t}</span>`; }).join('')}
  </div>
  <div style="display:flex;gap:6px;padding:8px 12px;background:#f7f7f7;border-bottom:1px solid #ddd;align-items:center">
    <span class="btn outline" data-el="police" data-role="liste déroulante">Aptos ▾</span><span class="btn outline" data-el="taille" data-role="liste déroulante">11 ▾</span>
    <span class="btn" data-el="gras" data-role="bouton" style="font-weight:700">G</span><span class="btn" data-el="italique" data-role="bouton" style="font-style:italic">I</span><span class="btn" data-el="souligne" data-role="bouton" style="text-decoration:underline">S</span>
    <span class="btn" data-el="puces" data-role="bouton">• Puces</span><span class="btn" data-el="centrer" data-role="bouton">Centrer</span>
    <span class="btn outline" data-el="enregistrer" data-role="bouton" style="margin-left:auto">Enregistrer</span><span class="btn primary" data-el="partager" data-role="bouton">Partager</span>
  </div>
  <div style="width:760px;height:600px;margin:20px auto;background:white;box-shadow:0 1px 6px rgba(0,0,0,.15);padding:60px">
    <h1 style="font-size:26px;margin-bottom:14px">Rapport annuel 2026</h1>
    <p style="line-height:1.7">Cette année, le chiffre d’affaires a progressé de 12 % grâce aux nouveaux contrats de maintenance. Les effectifs sont passés de 18 à 23 personnes. Les priorités pour 2027 sont la formation et la réduction des délais de livraison.</p>
  </div>${taskbar}`,
};

const out = 'ecrans';
mkdirSync(out, { recursive: true });
const browser = await chromium.launch();
const page = await browser.newPage({ viewport: { width: 1280, height: 800 }, deviceScaleFactor: 1 });
const truth = {};
for (const [name, html] of Object.entries(screens)) {
  await page.setContent(html);
  await page.screenshot({ path: `${out}/${name}.png` });
  truth[name] = await page.$$eval('[data-el]', nodes => nodes.map(node => {
    const r = node.getBoundingClientRect();
    const text = (node.getAttribute('aria-label') || node.innerText || node.textContent || '').replace(/\s+/g, ' ').trim();
    return { id: node.dataset.el, role: node.dataset.role, name: text, box: [Math.round(r.left), Math.round(r.top), Math.round(r.right), Math.round(r.bottom)] };
  }));
}
// Les mêmes écrans réduits à 768 × 480 (facteur 0,6) : moins de jetons d'image pour un modèle local, le pointeur étant
// ensuite recalé par l'OCR sur le texte visible.
mkdirSync(`${out}/petit`, { recursive: true });
const small = await browser.newPage({ viewport: { width: 768, height: 480 }, deviceScaleFactor: 0.6 });
await small.setViewportSize({ width: 1280, height: 800 });
for (const [name, html] of Object.entries(screens)) {
  await small.setContent(html);
  await small.screenshot({ path: `${out}/petit/${name}.png` });
}
await browser.close();
writeFileSync(`${out}/verite-terrain.json`, JSON.stringify(truth, null, 1));
console.log(Object.keys(truth).map(k => `${k}: ${truth[k].length} éléments`).join('\n'));

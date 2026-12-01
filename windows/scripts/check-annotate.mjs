// Checks the JSON of `drawstage-probe.mjs … annotate` (voice-synchronised annotations, PR #23) and writes a summary.
// Fails when, in the light or dark theme, the run had errors, did not finish, did not ask for the 5 anchors, drew
// fewer than 8 marks or offered other buttons than « Garder » and « Note » (never picture or video); when the note
// kept fewer than 5 items; or when the annotations did not fade and close.
import fs from 'node:fs';

const text = fs.readFileSync(process.argv[2], 'utf8');
const results = JSON.parse(text.slice(text.indexOf('{')));
const failures = [];
for (const theme of ['light', 'dark']) {
  const run = results[theme];
  if (!run) { failures.push(`${theme} : absent`); continue; }
  if ((run.errors || []).length > 0) failures.push(`${theme} : erreurs ${run.errors.join(' | ')}`);
  if (run.finished !== true) failures.push(`${theme} : pas terminé`);
  if (run.anchorsAsked !== 5) failures.push(`${theme} : ${run.anchorsAsked} ancres demandées au lieu de 5`);
  if (!(run.marks >= 8)) failures.push(`${theme} : ${run.marks} marques (au moins 8)`);
  const buttons = run.buttons || [];
  if (!buttons.includes('keep') || !buttons.includes('note')) failures.push(`${theme} : boutons Garder ou Note absents`);
  if (buttons.includes('picture') || buttons.includes('video')) failures.push(`${theme} : bouton image ou vidéo proposé`);
}
if (!((results.saveNote?.items || []).length >= 5)) failures.push(`note : ${(results.saveNote?.items || []).length} éléments (au moins 5)`);
if (results.fadedAndClosed !== true) failures.push('les annotations ne se sont pas effacées puis fermées');

const lines = ['### Annotations synchronisées avec la voix', ''];
for (const theme of ['light', 'dark']) {
  const run = results[theme] || {};
  lines.push(`- ${theme === 'light' ? 'Clair' : 'Sombre'} : ${run.marks ?? 0} marques, ${run.anchorsAsked ?? 0} ancres, boutons ${(run.buttons || []).join(', ')}`);
}
lines.push(`- Note gardée : ${(results.saveNote?.items || []).length} éléments ; effacement et fermeture : ${results.fadedAndClosed === true ? 'oui' : 'non'}`);
lines.push(failures.length === 0 ? '- Résultat : réussi' : `- Échecs : ${failures.join(' ; ')}`);
if (process.env.GITHUB_STEP_SUMMARY) fs.appendFileSync(process.env.GITHUB_STEP_SUMMARY, lines.join('\n') + '\n');
console.log(lines.join('\n'));
process.exit(failures.length === 0 ? 0 : 1);

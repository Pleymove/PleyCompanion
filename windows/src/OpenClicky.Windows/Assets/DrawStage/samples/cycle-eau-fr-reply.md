```js
step(1); say("L'eau de la Terre ne disparaît jamais : elle tourne en rond. Tout commence avec la mer, chauffée par le soleil.")
const c = {x: W * 0.36, y: H * 0.04, w: W * 0.6, h: H * 0.8}
card(c.x, c.y, c.w, c.h, {title: "Le cycle de l'eau"})
const L = c.x, T = c.y, R = c.x + c.w
const ground = T + c.h - 82
const sun = {x: L + 95, y: T + 120}
circle(sun.x, sun.y, 40, {color: 'orange', fill: 'yellow', fillOpacity: 0.7})
for (const k of range(8)) line([polar(sun.x, sun.y, 52, k * PI / 4), polar(sun.x, sun.y, 70, k * PI / 4)], {color: 'orange', width: 3})
const shore = L + 0.46 * c.w
rect(L + 24, ground - 96, shore - L - 24, 96, {color: 'blue', fill: 'blue', fillOpacity: 0.35})
curve([[L + 24, ground - 96], [L + 80, ground - 106], [L + 140, ground - 92], [L + 200, ground - 104], [L + 260, ground - 92], [shore, ground - 98]], {color: 'blue', width: 3})
text(L + 110, ground - 40, 'mer', {color: 'blue', size: 24, bold: true})
const peak1 = [shore + 130, T + 280], peak2 = [R - 110, T + 250]
poly([[shore, ground], [shore, ground - 60], peak1, [shore + 215, T + 330], peak2, [R - 24, T + 330], [R - 24, ground]], {color: 'green', fill: 'green', fillOpacity: 0.35})
poly([[peak1[0] - 28, peak1[1] + 34], peak1, [peak1[0] + 26, peak1[1] + 30]], {color: 'grey', fill: 'white', fillOpacity: 0.9, width: 2})
poly([[peak2[0] - 30, peak2[1] + 38], peak2, [peak2[0] + 28, peak2[1] + 34]], {color: 'grey', fill: 'white', fillOpacity: 0.9, width: 2})
text(R - 95, ground - 30, 'terre', {color: 'green', size: 24, bold: true})

step(2); say("Le soleil réchauffe la mer. Une partie de l'eau devient de la vapeur invisible qui monte dans l'air : c'est l'évaporation.")
for (const k of range(3)) {
  const x0 = L + 150 + k * 70
  arrow([[x0, ground - 115], [x0 - 12, ground - 150], [x0 + 12, ground - 185], [x0 - 12, ground - 220], [x0, ground - 255]], {color: 'red', width: 3})
}
text(L + 220, ground - 280, 'évaporation', {color: 'red', size: 24})

step(3); say("En montant, la vapeur se refroidit et forme de minuscules gouttes : c'est la condensation, qui fabrique les nuages.")
const cloud = (cx, cy, s) => {
  for (const [dx, dy, r] of [[-38, 8, 26], [-12, -12, 32], [22, -6, 30], [46, 10, 24], [4, 14, 28]]) circle(cx + dx * s, cy + dy * s, r * s, {color: 'grey', fill: 'white', fillOpacity: 0.95, width: 2})
}
cloud(L + 300, T + 110, 0.8)
text(L + 300, T + 175, 'condensation', {color: 'purple', size: 24})
arrow([[L + 370, T + 100], [L + 440, T + 88], [R - 210, T + 96]], {color: 'teal', width: 3})
text(L + 445, T + 70, 'le vent pousse', {color: 'teal', size: 20, align: 'start'})
cloud(R - 150, T + 120, 1.1)

step(4); say("Quand les gouttes deviennent trop lourdes, elles tombent : ce sont les précipitations, la pluie ou la neige.")
for (const k of range(6)) {
  const x0 = R - 215 + k * 26
  line([[x0, T + 168 + (k % 2) * 12], [x0 - 10, T + 215 + (k % 2) * 12]], {color: 'blue', width: 3})
  line([[x0 - 14, T + 228 + (k % 2) * 12], [x0 - 22, T + 262 + (k % 2) * 12]], {color: 'blue', width: 3})
}
text(R - 240, T + 215, 'pluie', {color: 'blue', size: 24, align: 'end'})

step(5); say("L'eau de pluie ruisselle sur la montagne, rejoint la rivière, puis retourne à la mer. Et tout recommence.")
arrow([[R - 140, T + 340], [R - 190, ground - 100], [shore + 140, ground - 40], [shore + 60, ground - 25], [shore - 10, ground - 40]], {color: 'blue', width: 5})
text(R - 95, T + 392, 'ruissellement', {color: 'blue', size: 22})
arrow([[R - 70, ground - 20], [R - 70, ground + 12], [shore + 40, ground + 12]], {color: 'brown', width: 2, dashed: true})
text(R - 250, ground + 34, 'nappe souterraine', {color: 'brown', size: 18})

step(6); say("Retenez ceci : évaporation, condensation, précipitations, ruissellement, puis le cycle recommence sans fin.")
highlight(L + 30, T + c.h - 42, c.w - 60, 34, {color: 'yellow'})
text(L + 45, T + c.h - 25, 'évaporation, nuages, pluie, rivière, mer… et on recommence', {align: 'start', size: 21})
```

```js
step(1); say("Une fusée, c'est un long tube rempli de carburant, avec un moteur tout en bas.")
const c = {x: W * 0.5, y: H * 0.05, w: W * 0.46, h: H * 0.78}
card(c.x, c.y, c.w, c.h, {title: 'Comment vole une fusée'})
const x = c.x + c.w * 0.36, top = c.y + 110, w = 90, h = c.h * 0.34
poly([[x, top + 40], [x + w / 2, top - 20], [x + w, top + 40]], {color: 'red', fill: 'red', fillOpacity: 0.5})
rect(x, top + 40, w, h, {color: 'ink', fill: 'white', fillOpacity: 0.9})
rect(x + w - 14, top + 40, 14, h, {color: 'grey', fill: 'grey', fillOpacity: 0.35, width: 1})
poly([[x, top + h - 10], [x - 40, top + h + 40], [x, top + h + 40]], {color: 'red', fill: 'red', fillOpacity: 0.5})
poly([[x + w, top + h - 10], [x + w + 40, top + h + 40], [x + w, top + h + 40]], {color: 'red', fill: 'red', fillOpacity: 0.5})
circle(x + w / 2, top + 100, 16, {color: 'blue', fill: 'teal', fillOpacity: 0.5})
text(x + w + 60, top + h * 0.55, 'carburant', {align: 'start', size: 22})
arrow([[x + w + 55, top + h * 0.55], [x + w - 6, top + h * 0.55]], {color: 'ink', width: 2})

step(2); say("Le moteur brûle ce carburant et rejette des gaz très chauds vers le bas, à grande vitesse.")
poly([[x + 25, top + h + 40], [x + w - 25, top + h + 40], [x + w - 10, top + h + 70], [x + 10, top + h + 70]], {color: 'grey', fill: 'grey', fillOpacity: 0.6})
curve([[x + 20, top + h + 75], [x + w / 2 - 15, top + h + 140], [x + w / 2, top + h + 175], [x + w / 2 + 15, top + h + 140], [x + w - 20, top + h + 75]], {color: 'orange', width: 5, fill: 'yellow', fillOpacity: 0.35})
arrow([[x + w / 2, top + h + 95], [x + w / 2, top + h + 155]], {color: 'orange'})
text(x + w + 50, top + h + 130, 'gaz chauds vers le bas', {color: 'orange', align: 'start', size: 22})

step(3); say("Chaque poussée a une poussée en retour : les gaz poussent la fusée vers le haut. C'est la poussée.")
arrow([[x - 70, top + h * 0.75], [x - 70, top + h * 0.15]], {color: 'green', width: 5})
text(x - 80, top + h * 0.08, 'poussée', {color: 'green', align: 'end', size: 28, bold: true})

step(4); say("Retenez ceci : la fusée avance parce qu'elle pousse les gaz dans l'autre sens.")
highlight(c.x + 30, c.y + c.h - 70, c.w - 60, 40, {color: 'yellow'})
text(c.x + 40, c.y + c.h - 50, 'action = réaction (3e loi de Newton)', {align: 'start', size: 22})
```

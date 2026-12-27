// Optional source-asset regeneration. Release builds use the checked-in ICO.
const fs = require('node:fs');
const path = require('node:path');
const { Resvg } = require(require.resolve('@resvg/resvg-js', {
  paths: [__dirname, path.join(__dirname, '../build/blue')]
}));
const svg = fs.readFileSync(path.join(__dirname, 'mark.svg'), 'utf8');
const pixels = [16,20,24,28,32,36,40,48,56,64,72,80,96,128,192,256];
const header = Buffer.alloc(6 + 16 * pixels.length);
header.writeUInt16LE(1,2);
header.writeUInt16LE(pixels.length,4);
let offset = header.length;
const pngs = pixels.map((n,i) => {
  // Hint the fine lines at taskbar sizes. Larger surfaces use the exact original vector.
  const weight = n <= 16 ? .37 : n <= 20 ? .25 : n <= 24 ? .17 : n <= 32 ? .095 : n <= 40 ? .045 : 0;
  let mark=svg;
  if (weight) mark=mark.replace('<path fill="#fff"','<path fill="#fff" stroke="#fff" stroke-width="'+weight+'" stroke-linejoin="round"')
      .replace('translate(4.55 4.25) scale(2.30)','translate(3.32 3.2) scale(2.40)');
  const png=Buffer.from(new Resvg(mark, {fitTo:{mode:'width',value:n}}).render().asPng());
  if(png.readUInt32BE(16)!==n||png.readUInt32BE(20)!==n) throw Error('Bad dimensions');
  const start=6+16*i;
  header[start]=header[start+1]=n%256;
  header.writeUInt16LE(1,start+4);
  header.writeUInt16LE(32,start+6);
  header.writeUInt32LE(png.length,start+8);
  header.writeUInt32LE(offset,start+12);
  offset+=png.length;
  return png;
});
fs.writeFileSync(path.join(__dirname,'msi-dragon-blue.ico'),Buffer.concat([header,...pngs]));
fs.writeFileSync(path.join(__dirname,'../src/Panel/Web/mark.svg'),svg);
console.log('MSI blue dragon: '+pixels.join(', ')+' px');

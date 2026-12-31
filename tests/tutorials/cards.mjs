// The opening and closing cards, in each app's own colours
const card = (background, ink, soft, inner) => `<!doctype html><html><body style="margin:0;width:1440px;height:810px;display:flex;flex-direction:column;align-items:center;justify-content:center;text-align:center;background:${background};color:${ink};font-family:'Segoe UI',system-ui,sans-serif">
  <style>h1{margin:0;font-size:96px;letter-spacing:-.02em}p{margin:18px 0 0;font-size:34px;color:${soft}}h2{margin:0 80px;font-size:44px;line-height:1.4}</style>${inner}</body></html>`;

const looks = {
  Sync: ['radial-gradient(120% 120% at 30% 0%, #4a2478, #2a1346 70%)', '#ffffff', '#d9c9f2'],
  ORBIT: ['radial-gradient(90% 110% at 75% 10%, #c9b5ff, #efe4f7 45%, #f2f0f8)', '#17101f', '#4b4358'],
};
export const openingCard = (name) => card(...looks[name], `<h1>${name}</h1><p>Quick start</p>`);
export const closingCard = (name) => card(...looks[name], `<h2>Stuck? Open Help, or ask your team lead.</h2><p>${name}</p>`);

const {chromium}=require('playwright')
const assert=require('node:assert/strict')
const path=require('node:path')
const {pathToFileURL}=require('node:url')
async function run(){
 const browser=await chromium.launch({channel:'msedge'})
 try{
 const page=await browser.newPage()
 if(process.argv[2]){
  await page.goto(pathToFileURL(path.resolve(process.argv[2])).href)
  await page.getByText('Vorschau').click()
  await page.waitForSelector('tbody tr')
  assert.equal(await page.locator('tbody tr').count(),4)
 }
 const player={displayName:'Test',eggPaste:123,meat:7}
 const commands={register:'!dinostart',details:'!dino',feed:'!fuettern',arena:'!arena',release:'!release',confirm:'!confirm',favorite:'!fav',unfavorite:'!unfav'}
 const dinos=Array.from({length:6},(_,i)=>({id:'abcdef12'+i+'0'.repeat(23),species:'Rex',nickname:'Test'+i,level:100-i,hpPercent:i?100:0,deadMinutes:12,favorite:!i}))
 let session='a',data={player,commands,dinos}
 await page.route('https://viewer.test/**',route=>{
  const file=new URL(route.request().url()).pathname
  if(file==='/api/me')return route.fulfill({json:data,headers:{'X-Session':session,'X-Expires':String(Date.now()+60000)}})
  if(file==='/auth/logout')return route.fulfill({status:204})
  return route.fulfill({path:path.join('DinoTame.Viewer/wwwroot',file==='/'?'index.html':file)})
 })
 page.setDefaultTimeout(4000)
 for(const width of [1440,390]){
  await page.setViewportSize({width,height:844})
  await page.goto('https://viewer.test/')
  await page.waitForSelector('tbody tr')
  assert(await page.evaluate(()=>document.documentElement.scrollWidth<=innerWidth))
  const boxes=page.locator('tbody input')
  await boxes.first().check()
  assert.equal(await page.inputValue('#cmd'),'!dino abcdef120')
  await page.selectOption('#action','arena')
  assert(await page.isDisabled('#copy'))
  await page.selectOption('#action','release')
  for(let i=1;i<6;i++)await boxes.nth(i).check()
  assert(await page.isDisabled('#copy'))
  await page.check('#fav')
  assert.equal(await page.inputValue('#cmd'),'!release abcdef120')
  await page.fill('#query','Test2')
  assert.equal(await page.inputValue('#cmd'),'')
 }
 player.displayName='Neu'
 await page.click('#refresh')
 await page.waitForSelector('#owner:text("Neu")')
 session='b';data={player:{...player,displayName:'Anderes Konto'},commands,dinos:[]}
 await page.click('#refresh')
 await page.waitForSelector('#status:text("leer")')
 assert.equal(await page.locator('tbody tr').count(),0)
 data={commands}
 await page.click('#refresh')
 await page.waitForSelector('#sync:text("dinostart")')
 await page.click('#logout')
 await page.waitForSelector('#login')
 assert.equal(await page.textContent('#owner'),'Sammlung v2')
 console.log('Viewer UI OK')
 }finally{await browser.close()}
}
run().catch(e=>{console.error(e);process.exitCode=1})

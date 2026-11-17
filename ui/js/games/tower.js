import { h, fitCanvas, loop, cssVar, holdSmooth } from '../core/util.js';
import { sfx } from '../core/sound.js';
import { stackLanding } from './arcade-model.js';

export default {
  mount(host,api) {
    const canvas=h('canvas.tower-canvas',{'aria-label':'左右移動的平台；按落下或空白鍵疊高'});
    const floorLabel=h('b.num','0'),comboLabel=h('b','準備出發'),message=h('div.tower-feedback',{'aria-live':'polite'});
    const drop=h('button.gummy.tower-drop',{onclick:()=>land()},'落下 · Space');
    const pauseButton=h('button.arcade-tool',{onclick:()=>pause()},'暫停');
    const overlay=h('div.arcade-overlay');
    const shell=h('div.tower-game',canvas,h('div.tower-top',
      h('div',h('span.arcade-eyebrow','JUST ONE MORE FLOOR'),h('h2','疊疊高')),
      h('div.tower-facts',h('div',h('span','樓層'),floorLabel),h('div',h('span','連續完美'),comboLabel))),
      message,h('div.tower-bottom',h('p','對準再落下。連續完美 3 次，平台會長回來一點。'),h('div',pauseButton,drop)),overlay);
    shell.tabIndex=0;host.append(shell);
    const st=fitCanvas(canvas,()=>draw());
    let mode='ready',blocks=[],moving=null,cuts=[],score=0,streak=0,camera=0,stop=null,cooldown=0,reported=false,flash=0,destroyed=false;
    function box(x,y,width,hue,alpha=1,angle=0) {
      const c=st.ctx,depth=16,height=22;
      c.save();c.translate(x+width/2,y);c.rotate(angle);c.globalAlpha=alpha;x=-width/2;
      c.fillStyle=`hsl(${hue} 65% 55%)`;c.beginPath();c.moveTo(x,0);c.lineTo(x+width,0);c.lineTo(x+width,height);c.lineTo(x,height);c.closePath();c.fill();
      c.fillStyle=`hsl(${hue} 72% 72%)`;c.beginPath();c.moveTo(x,0);c.lineTo(x+depth,-depth*.65);c.lineTo(x+width+depth,-depth*.65);c.lineTo(x+width,0);c.closePath();c.fill();
      c.fillStyle=`hsl(${hue} 55% 43%)`;c.beginPath();c.moveTo(x+width,0);c.lineTo(x+width+depth,-depth*.65);c.lineTo(x+width+depth,height-depth*.65);c.lineTo(x+width,height);c.closePath();c.fill();c.restore();
    }
    function draw() {
      if(destroyed)return;
      const c=st.ctx,w=st.w,H=st.h,s=Math.min(w/560,H/600),ground=H*(H<350?.62:.78);
      c.clearRect(0,0,w,H);
      const bg=c.createLinearGradient(0,0,w,H);bg.addColorStop(0,cssVar('--bg1')||'#f5e7fa');bg.addColorStop(1,cssVar('--bg2')||'#ffe4ed');c.fillStyle=bg;c.fillRect(0,0,w,H);
      c.save();c.translate(w/2,ground);c.scale(s,s);
      c.fillStyle='rgba(100,70,130,.08)';c.beginPath();c.ellipse(10,40,210,32,0,0,Math.PI*2);c.fill();
      // Only the visible part of a long tower is painted.
      for(let i=Math.max(0,blocks.length-30);i<blocks.length;i++)box(blocks[i].x,-i*22+camera,blocks[i].width,(260+i*9)%360);
      if(moving&&mode!=='over') {
        const y=-blocks.length*22+camera-12;
        c.save();c.globalAlpha=.15;c.fillStyle=cssVar('--ink')||'#62365f';c.fillRect(moving.x,-(blocks.length-1)*22+camera, moving.width,3);c.restore();
        box(moving.x,y,moving.width,(260+blocks.length*9)%360);
      }
      for(const part of cuts)box(part.x,part.y+camera,part.width,part.hue,Math.max(0,1-part.age/1.3),part.angle);
      if(flash>0){c.strokeStyle=`rgba(255,255,255,${flash})`;c.lineWidth=3;c.strokeRect(blocks[blocks.length-1].x-8,-(blocks.length-1)*22+camera-6,blocks[blocks.length-1].width+16,34);}
      c.restore();
    }
    function frame(dt) {
      if(mode!=='playing'||document.hidden)return false;
      cooldown=Math.max(0,cooldown-dt);flash=Math.max(0,flash-dt*3);
      const speed=120+Math.min(210,(blocks.length-1)*9);
      moving.x+=moving.dir*speed*dt;
      if(moving.x>250-moving.width){moving.x=250-moving.width;moving.dir=-1;}
      if(moving.x< -250){moving.x=-250;moving.dir=1;}
      camera+=(Math.max(0,(blocks.length-8)*22)-camera)*Math.min(1,dt*7);
      cuts=cuts.filter(p=>p.age<1.3);
      for(const p of cuts){p.age+=dt;p.vy+=550*dt;p.y+=p.vy*dt;p.x+=p.vx*dt;p.angle+=p.spin*dt;}
      draw();
    }
    function startLoop(){if(!stop&&!destroyed){stop=loop(frame);holdSmooth(true);}}
    function stopLoop(){if(stop){stop();stop=null;holdSmooth(false);}}
    function spawn(){const base=blocks[blocks.length-1],right=blocks.length%2===0;moving={x:right?250-base.width:-250,width:base.width,dir:right?-1:1};cooldown=.17;}
    function finish(){if(!reported&&score>0){reported=true;api.over(score);}}
    function land() {
      if(mode!=='playing'||cooldown>0||document.hidden)return;
      const base=blocks[blocks.length-1],result=stackLanding(base,moving,streak);
      if(!result){mode='over';stopLoop();finish();sfx.fail();draw();showResult();return;}
      streak=result.streak;score+=result.points;blocks.push({x:result.x,width:result.width});
      // Keep state bounded during unusually long runs.
      if(blocks.length>500){blocks=blocks.slice(-250);camera=Math.max(0,camera-250*22);}
      if(result.cut&&result.cut.width>0)cuts.push({...result.cut,y:-(blocks.length-1)*22-12,vy:20,vx:moving.dir*40,age:0,angle:0,spin:moving.dir*1.6,hue:(260+(blocks.length-1)*9)%360});
      floorLabel.textContent=String(floors++);comboLabel.textContent=streak?'×'+streak:'—';api.setScore(score);
      if(score>api.best())api.saveBest(score);
      message.textContent=result.perfect?(streak>=3?'PERFECT · 平台回復！':'PERFECT +'+result.points):'再高一層 +'+result.points;
      message.classList.toggle('perfect',result.perfect);flash=result.perfect?1:0;
      result.perfect?sfx.success():sfx.pop();spawn();draw();
    }
    let floors=1;
    function resumePlay(){mode='playing';overlay.classList.add('hidden');drop.disabled=false;cooldown=.2;startLoop();shell.focus({preventScroll:true});}
    function pause(){
      if(mode!=='playing')return;mode='paused';stopLoop();drop.disabled=true;
      overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow','TAKE A BREATH'),h('h2','先停在這一層'),h('p','回來後按繼續，平台才會再次移動。'),h('button.gummy',{onclick:resumePlay},'繼續疊高')));overlay.classList.remove('hidden');draw();
    }
    function showResult(){
      drop.disabled=true;
      overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow','SO CLOSE'),h('h2','再來一次，能更高'),h('strong.num',(floors-1)+' 層'),h('p',`這次拿到 ${score} 分。錯開的平台會被削掉，對齊就能保住寬度。`),h('button.gummy',{onclick:()=>{restart();resumePlay();}},'再挑戰一次')));overlay.classList.remove('hidden');
    }
    function restart(){
      finish();stopLoop();mode='ready';score=streak=camera=flash=0;floors=1;reported=false;cuts=[];blocks=[{x:-120,width:240}];spawn();
      floorLabel.textContent='0';comboLabel.textContent='—';message.textContent='';api.setScore(0);drop.disabled=true;
      overlay.replaceChildren(h('div.arcade-result',h('span.arcade-eyebrow','A GAME OF PERFECT TIMING'),h('h2','一點，就往上疊。'),h('p','按下落下，讓移動的平台對準下方。沒對齊的部分會被削掉，完全錯開就結束。'),h('button.gummy',{onclick:resumePlay},'開始挑戰')));overlay.classList.remove('hidden');draw();
    }
    const visible=()=>{if(document.hidden)pause();};document.addEventListener('visibilitychange',visible);
    canvas.addEventListener('pointerdown',e=>{if(e.isPrimary&&e.button===0){e.preventDefault();land();}});
    shell.addEventListener('keydown',e=>{
      if(e.repeat||e.ctrlKey||e.altKey||e.metaKey||e.target.closest('button'))return;
      if(e.code==='Space'||e.key==='Enter'){e.preventDefault();land();}
      if(e.key==='Escape')pause();
    });
    restart();
    return {restart,pause,resume(){draw();},destroy(){destroyed=true;stopLoop();finish();st.dispose();document.removeEventListener('visibilitychange',visible);shell.remove();}};
  },
};

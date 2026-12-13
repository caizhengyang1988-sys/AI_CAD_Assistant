// Lightweight orthographic preview of the validated plan. These triangles
// never enter the macro and are not used to judge the SOLIDWORKS result.
window.PlanView = (() => {
  const ring=(r,x=0,y=0,count=32)=>Array.from({length:count},(_,i)=>{
    const a=2*Math.PI*i/count;return [x+r*Math.cos(a),y+r*Math.sin(a)];
  });
  const rect=(w,h,x=0,y=0,r=0)=>{
    const corners=[[1,1],[-1,1],[-1,-1],[1,-1]];
    return corners.flatMap(([sx,sy],i)=>Array.from({length:r?6:1},(_,j)=>{
      const t=(i+j/5)*Math.PI/2;
      return [x+sx*(w/2-r)+r*Math.cos(t),y+sy*(h/2-r)+r*Math.sin(t)];
    }));
  };
  function path(p) {
    if(p.length===2)return p;
    const [[x,y],[u,v],[w,h]]=p;
    const d=2*(x*(v-h)+u*(h-y)+w*(y-v));
    const a=x*x+y*y,b=u*u+v*v,c=w*w+h*h;
    const cx=(a*(v-h)+b*(h-y)+c*(y-v))/d,cy=(a*(w-u)+b*(x-w)+c*(u-x))/d;
    const t=Math.atan2(y-cy,x-cx),r=Math.hypot(x-cx,y-cy);
    let dt=Math.atan2(h-cy,w-cx)-t;
    if(dt*d<0)dt+=Math.sign(d)*Math.PI*2;
    return Array.from({length:29},(_,i)=>[cx+r*Math.cos(t+dt*i/28),cy+r*Math.sin(t+dt*i/28)]);
  }
  function triangles(steps) {
    const out=[];
    for(const [index,s] of steps.entries()){
      if(s.op==='cut')continue;
      const n='XYZ'.indexOf(s.axis),u=n===0?2:0,v=n===1?2:1;
      const color=parseInt((s.color||'#5185be').slice(1),16);
      const tint=[color>>16,(color>>8)&255,color&255];
      const world=([x,y,z])=>{const p=s.at.slice();p[u]+=x;p[v]+=y;p[n]+=z;return p;};
      const face=(a,b,c)=>out.push({a:world(a),b:world(b),c:world(c),tint,index});
      function bridge(a,b){
        for(let i=0;i<a.length;i++){
          const j=(i+1)%a.length;
          face(a[i],a[j],b[i]);face(b[i],a[j],b[j]);
        }
      }
      function cap(loops,z){
        const {vertices,holes}=earcut.flatten(loops),ix=earcut.default(vertices,holes,2);
        const p=loops.flat().map(([a,b])=>[a,b,z]);
        for(let i=0;i<ix.length;i+=3)face(p[ix[i]],p[ix[i+1]],p[ix[i+2]]);
      }
      if(s.op==='revolve'){
        const layers=s.points.map(([r,z])=>ring(r).map(([x,y])=>[x,y,z]));
        layers.forEach((a,i)=>bridge(a,layers[(i+1)%layers.length]));
      }else if(s.op==='sweep'){
        const line=path(s.points),layers=line.map(([x,y],i)=>{
          const a=line[Math.max(0,i-1)],b=line[Math.min(i+1,line.length-1)];
          const t=Math.atan2(b[1]-a[1],b[0]-a[0]);
          return ring(s.size[0]/2,0,0,16).map(([r,z])=>[x-r*Math.sin(t),y+r*Math.cos(t),z]);
        });
        for(let i=1;i<layers.length;i++)bridge(layers[i-1],layers[i]);
        for(const r of [layers[0],layers.at(-1)])for(let i=2;i<r.length;i++)face(r[0],r[i-1],r[i]);
      }else if(s.op==='loft'){
        let last;
        for(const [j,[z,x,y,w,h]] of s.sections.entries()){
          const p=h?rect(w,h,x,y):ring(w/2,x,y);
          if(j===0||j===s.sections.length-1)cap([p],z);
          const next=p.map(pt=>[...pt,z]);
          if(last)bridge(last,next);
          last=next;
        }
      }else{
        const box=s.op==='box',d=(box?s.size[n]:s.size.at(-1))/2;
        const loops=[box?rect(s.size[u],s.size[v],0,0,s.radius):s.op==='profile'?s.points:ring(s.size[0]/2)];
        if(s.op==='tube')loops.push(ring(s.size[1]/2));
        for(const [x,y,diam] of s.holes)loops.push(ring(diam/2,x,y,20));
        cap(loops,-d);cap(loops,d);
        for(const p of loops)bridge(p.map(q=>[...q,-d]),p.map(q=>[...q,d]));
      }
    }
    return out;
  }
  // CPU depth buffer keeps overlapping components correct on machines with
  // WebView GPU acceleration turned off.
  function draw(canvas,mesh,angle,tilt,focus){
    const w=canvas.width,h=canvas.height,g=canvas.getContext('2d');
    const ca=Math.cos(angle),sa=Math.sin(angle),ct=Math.cos(tilt),st=Math.sin(tilt);
    let left=Infinity,right=-Infinity,top=Infinity,bottom=-Infinity;
    const project=([x,y,z])=>{
      const u=x*ca-z*sa,f=x*sa+z*ca,v=-y*ct+f*st;
      left=Math.min(left,u);right=Math.max(right,u);top=Math.min(top,v);bottom=Math.max(bottom,v);
      return [u,v,y*st+f*ct];
    };
    const vertices=mesh.map(t=>[project(t.a),project(t.b),project(t.c)]);
    const scale=.83*Math.min(w/(right-left),h/(bottom-top));
    const image=g.createImageData(w,h),pixels=image.data,depth=new Float32Array(w*h).fill(-Infinity);
    for(const [k,tri] of vertices.entries()){
      for(const p of tri){p[0]=(p[0]-(left+right)/2)*scale+w/2;p[1]=(p[1]-(top+bottom)/2)*scale+h/2;p[2]*=scale;}
      const [[x0,y0,z0],[x1,y1,z1],[x2,y2,z2]]=tri;
      const ax=x1-x0,ay=y1-y0,az=z1-z0,bx=x2-x0,by=y2-y0,bz=z2-z0;
      const det=ax*by-ay*bx;if(Math.abs(det)<1e-6)continue;
      const nx=ay*bz-az*by,ny=az*bx-ax*bz;
      const light=((-nx*.38-ny*.7+det*.60)*Math.sign(det))/Math.hypot(nx,ny,det);
      const rgb=(focus===null?mesh[k].tint:mesh[k].index===focus?[39,112,252]:[180,195,214])
        .map(c=>c*(.67+.43*light)+14);
      const endX=Math.ceil(Math.max(x0,x1,x2)),endY=Math.ceil(Math.max(y0,y1,y2));
      for(let y=Math.floor(Math.min(y0,y1,y2));y<=endY;y++){
        for(let x=Math.floor(Math.min(x0,x1,x2));x<=endX;x++){
          const a=((x-x0)*by-(y-y0)*bx)/det,b=(ax*(y-y0)-ay*(x-x0))/det;
          if(a<0||b<0||a+b>1)continue;
          const z=z0+az*a+bz*b,i=y*w+x;
          if(depth[i]>=z)continue;
          depth[i]=z;const o=i*4;
          pixels[o]=rgb[0];pixels[o+1]=rgb[1];pixels[o+2]=rgb[2];pixels[o+3]=255;
        }
      }
    }
    g.putImageData(image,0,0);
  }
  const view=(holder,steps)=>{
    const {node,button}=Views;
    const canvas=node('canvas'),strip=node('div','preview-strip');
    let angle=.65,tilt=.34,focus=null,start,frame=0,mesh;
    const paint=()=>{
      if(frame)return;
      frame=requestAnimationFrame(()=>{
        frame=0;
        if(!canvas.isConnected)return;
        canvas.width=Math.min(1024,Math.max(380,canvas.clientWidth*2));canvas.height=canvas.clientHeight*2;
        try{mesh??=triangles(steps);draw(canvas,mesh,angle,tilt,focus);}
        catch{holder.textContent='预览暂不可用，请查看建模步骤。';}
      });
    };
    canvas.onpointerdown=e=>{canvas.setPointerCapture(e.pointerId);start=[e.clientX,e.clientY,angle,tilt];};
    canvas.onpointermove=e=>{
      if(!start)return;
      angle=start[2]-(e.clientX-start[0])*.014;tilt=Math.max(-1.55,Math.min(1.55,start[3]+(e.clientY-start[1])*.01));paint();
    };
    canvas.onlostpointercapture=()=>{start=null;};
    canvas.setAttribute('aria-label','概念预览，按住拖动旋转');
    const hint=node('span'), describe=()=>{hint.textContent=steps.some(s=>s.op==='cut')?'示意预览 · 未扣除切除体':'几何示意 · 拖动旋转';};
    describe();
    strip.append(hint,
      button('复位',()=>{angle=.65;tilt=.34;focus=null;paint();},'text-action'));
    holder.append(canvas,strip);
    const observer=new ResizeObserver(()=>{if(!canvas.isConnected)observer.disconnect();else paint();});
    observer.observe(canvas);
    const select=i=>{focus=focus===i?null:i;paint();};
    select.update=next=>{steps=next;focus=null;mesh=null;describe();paint();};
    select.dispose=()=>{observer.disconnect();cancelAnimationFrame(frame);mesh=null;};
    return select;
  };
  // Render only plan triangles onto a fresh canvas. Never capture the page, a
  // display, user files, a previous conversation or loaded network imagery.
  view.capture=steps=>{
    const mesh=triangles(steps);
    if(!mesh.length)throw Error('No solids');
    const sheet=document.createElement('canvas'),tile=document.createElement('canvas');
    const g=sheet.getContext('2d');
    sheet.width=1200;sheet.height=960;tile.width=596;tile.height=476;
    g.fillStyle='#d3dce7';g.fillRect(0,0,1200,960);
    const views=[[.65,.34,'ISO'],[0,0,'XY'],[0,Math.PI/2,'XZ'],[Math.PI/2,0,'ZY']];
    views.forEach(([a,t,label],i)=>{
      const x=600*(i%2),y=480*Math.floor(i/2);
      draw(tile,mesh,a,t,null);
      g.fillStyle='#fcfdff';g.fillRect(x+2,y+2,596,476);g.drawImage(tile,x+2,y+2);
      g.font='bold 18px sans-serif';g.fillStyle='#405270';g.fillText(label,x+14,y+27);
    });
    return sheet.toDataURL('image/png');
  };
  return view;
})();

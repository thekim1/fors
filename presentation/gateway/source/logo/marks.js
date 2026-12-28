// The one definition of both marks. Units: a 64 x 64 tile.
const lerp=(a,b,t)=>a+(b-a)*t, ss=(a,b,x)=>{const t=Math.min(1,Math.max(0,(x-a)/(b-a)));return t*t*(3-2*t)};
const W=(mouth,neck,out)=>p=>{const x=p.x,y=p.y;return x>24?lerp(neck,mouth,ss(24,64,x)):lerp(neck,out,ss(36,64,y))};
const stem=(w0,wm,w1)=>p=>p.y<32?lerp(wm,w0,ss(0,1,(32-p.y)/30)):lerp(wm,w1,ss(0,1,(p.y-32)/30));
const F=(a=9.8,b=8,c=10)=>[['M78 7.9C58 8.9 50.5 17.6 39 17.6C27 17.6 21.4 24 21.4 36C21.4 49 17.6 55 17.0 78',W(a,b,c)],['M78 30.1C58 31.1 51 39.8 41 39.8C29 39.8 22.6 44.5 20.4 54.5C19 61 17.5 67 17.0 78',W(a,b,c)]];
const arm=s=>`M20.6 32C33.5 32 35 ${32-15*s} 47 ${32-16*s}C55.5 ${32-16.8*s} 58.5 ${32-22.6*s} 78 ${32-24.1*s}`;
const K=(a=9.8,b=8.2,s0=9.6,sm=8.4,s1=10)=>[['M23 -14C22.4 9 21.2 18 20.6 32C20 46 17.6 55 17.0 78',stem(s0,sm,s1)],[arm(1),W(a,b,8)],[arm(-1),W(a,b,8)]];
const O={round:2.5,inner:3,r:15.5,sig:2.4,soft:.7,tol:.0004};

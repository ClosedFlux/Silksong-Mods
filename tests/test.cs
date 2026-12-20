using System;
class Test {
 static void Main(){
 int tests=0;
 foreach(int fps in new[]{30,60,90,120,144,240}){
 var s=new StickGesture();
 if(s.Read(true,true,0)!=0)throw new Exception();
 s.Read(false,true,.1f);
 float t=1;
 foreach(float sec in new[]{.08f,.33f,.7f,2f,.1f,.9f}){
 int shorts=0,longs=0;
 for(int i=0;i<=fps*sec;i++){int a=s.Read(true,true,t+i/(float)fps);if(a==1)shorts++;if(a==2)longs++;}
 int b=s.Read(false,true,t+sec);if(b==1)shorts++;if(b==2)longs++;
 if(shorts+longs!=1 || (sec>.55f)!=(longs==1))throw new Exception();
 t+=3;tests++;}
 s.Read(true,true,t);s.Read(true,false,t+.3f);
 if(s.Read(true,true,t+1)!=0||s.Read(false,true,t+2)!=0)throw new Exception();tests++;
 }
 Console.WriteLine(tests+" checks passed");}
}

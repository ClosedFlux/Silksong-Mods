using System;class Test{
 static int n;
 static void C(bool ok){n++;if(!ok)throw new Exception(n.ToString());}
 static bool H(float x,float y,float vx=0,float vy=0,float ex=0,float speed=0,int sign=1){return FaceRules.Hit(x,y,.3f,.4f,vx,vy,ex,0,3.6f,.1f,speed,.15f,sign);}
 static void Main(){
 C(H(0,2));C(!H(0,-2));C(!H(0,5));C(!H(2,2));C(!H(0,2,0,9));
 C(H(1.5f,2,10));C(!H(1,2,-10));C(!H(.9f,2,0,0,10));
 C(H(1.8f,3.4f,0,0,0,18));C(!H(-1.8f,3.4f,0,0,0,18));C(H(-1.8f,3.4f,0,0,0,18,-1));
 C(!FaceRules.Trigger(true,-2,5,4));C(!FaceRules.Trigger(false,-1,5,5));C(FaceRules.Trigger(false,-1,6,5));
 C(FaceRules.Trigger(false,12,11,10,true));
 C(!FaceRules.Trigger(false,12,11,11,true));
 C(!FaceRules.Trigger(true,0,11,10,true));
 C(FaceRules.Hit(0,1,.3f,.4f,0,9,0,0,3.6f,0,0,0,1,true));
 C(!FaceRules.Hit(0,2.5f,.3f,.4f,0,15,0,0,3.6f,0,0,0,1,true));
 C(!FaceRules.Hit(3,1,.3f,.4f,0,0,0,0,3.6f,0,0,0,1,true));
 for(int i=0;i<16;i++)C(FaceRules.Follow((i&1)>0,(i&2)>0,(i&4)>0,.05f,(i&8)>0)==(i==15));
 C(!FaceRules.Follow(true,true,true,1f,true));
 C(FaceRules.Follow(true,true,true,.016f,true));
 for(int mask=0;mask<8;mask++)C(FaceRules.Advance((mask&1)>0,(mask&2)>0,(mask&4)>0,.02f)==(mask==7));
 C(!FaceRules.Advance(true,true,true,1f));
 for(int limit=1;limit<40;limit++){C(FaceRules.Rebound(0,limit)==0);C(FaceRules.Rebound(1,limit)>limit);C(FaceRules.Rebound(limit+1,limit)==limit+1);}
 for(int k=0;k<32;k++)C(FaceRules.Early((k&1)>0,(k&2)>0,(k&4)>0,(k&8)>0,(k&16)>0)==(k==23));
 Console.WriteLine(n+" checks passed");}
}


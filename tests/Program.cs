using System;
using System.Threading;
using System.Threading.Tasks;
using System.Net.Http;
using AutoCadGeminiPanel;
static void Check(bool pass){if(!pass)throw new Exception("Failed");}
int calls=0;
var result=await PanelLogic.Send("gemini-test",true,m=>++calls==3?Task.FromResult("ok"):throw new HttpRequestException("test",null,(System.Net.HttpStatusCode)(calls==1?503:429)),Console.WriteLine,default);
Check(result.Model=="gemini-3.5-flash"&&calls==3);
Check(PanelLogic.Balanced("(progn (princ \"(test\") (princ))"));
Check(!PanelLogic.Balanced("((abc)"));
Check(!PanelLogic.Balanced("(abc) quit (abc)"));
Check(PanelLogic.Read("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"thought":true,"text":"hide"},{"text":"ok"}]}}]}""")=="ok");
try{PanelLogic.Read("""{"candidates":[{"finishReason":"MAX_TOKENS"}]}""");throw new Exception();}catch(FormatException){}
try{await PanelLogic.Send("gemini-test",true,m=>throw new Exception(),Console.WriteLine,new CancellationToken(true));throw new Exception();}catch(OperationCanceledException){}
calls=0;
try{await PanelLogic.Send("gemini-test",true,m=>{calls++;throw new HttpRequestException("403",null,System.Net.HttpStatusCode.Forbidden);},Console.WriteLine,default);throw new Exception();}catch(HttpRequestException){Check(calls==1);}
Console.WriteLine("PASS: 8 checks");

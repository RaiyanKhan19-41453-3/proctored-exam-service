import { useRef, useState } from 'react';
import { Stack, Title, TextInput, Button, Paper, Text, Radio, Checkbox, Textarea, Group, Badge, Alert, Progress } from '@mantine/core';
import { api, asArray, getToken, setToken as saveToken } from '../api';

const typeNames=['Single choice','Multiple choice','True / false','Short answer','Essay','Numeric','Coding'];
export function CandidatePage(){
  const [token,setTokenInput]=useState(getToken()),[examId,setExamId]=useState(''),[attemptToken,setAttemptToken]=useState(''),[assignmentId,setAssignmentId]=useState('');
  const [exam,setExam]=useState<any>(null),[attempt,setAttempt]=useState(''),[questions,setQuestions]=useState<any[]>([]),[answers,setAnswers]=useState<Record<string,any>>({});
  const [result,setResult]=useState<any>(null),[err,setErr]=useState(''),[notice,setNotice]=useState(''),[reportId,setReportId]=useState('');
  const [evidence,setEvidence]=useState<any[]>([]),[snapshotUrl,setSnapshotUrl]=useState('');
  const pendingSaves=useRef<Promise<void>[]>([]);
  const saveChains=useRef<Record<string,Promise<void>>>({});
  const qid=(q:any)=>q.questionId??q.id;
  const answerFor=(q:any)=>answers[qid(q)];
  const load=async()=>{setErr('');try{setExam(await api(`/api/exams/${examId}/public`));}catch(e:any){setErr(e.message);}};
  const begin=async()=>{setErr('');try{
    if(assignmentId) await api(`/api/candidate/consent?assignmentId=${assignmentId}&accepted=true`,{method:'POST'});
    const r:any=await api(`/api/attempts?examId=${examId}`,{body:{token:attemptToken}});
    setAttempt(r.attemptId); setQuestions(asArray(await api(`/api/attempts/${r.attemptId}/questions`)));
  }catch(e:any){setErr(e.message);}};
  // Serialise writes per question. A textarea fires save() on every keystroke;
  // without a chain those POSTs race and an older response can overwrite the
  // latest answer. Queueing them guarantees the last value is persisted last.
  // Keep every queued save so submission never races an answer write.
  const save=(id:string,response:unknown):Promise<void>=>{
    setAnswers(s=>({...s,[id]:response}));
    const prev=saveChains.current[id]??Promise.resolve();
    const next=prev.catch(()=>{}).then(async()=>{
      try{
        await api(`/api/attempts/${attempt}/answers`,{body:{questionId:id,responseJson:JSON.stringify(response)}});
      }catch(e:any){setErr(e.message);}
    });
    saveChains.current[id]=next;
    pendingSaves.current.push(next);
    return next;
  };
  const signal=async()=>{setErr('');setNotice('');try{
    await api(`/api/attempts/${attempt}/events`,{body:{type:2,severity:1,detailJson:'{"source":"candidate-ui"}',snapshotKey:null}});
    setNotice('Proctor event recorded');
  }catch(e:any){setErr(e.message);}};
  const verify=async()=>{setErr('');setNotice('');try{
    if(!assignmentId)throw new Error('Enter the assignment ID first');
    const r:any=await api(`/api/candidate/verify?assignmentId=${assignmentId}`,{body:btoa('demo-selfie-frame')});
    setNotice(`Identity verified: ${JSON.stringify(r)}`);
  }catch(e:any){setErr(e.message);}};
  const requestSnapshot=async()=>{setErr('');setNotice('');try{
    const r:any=await api(`/api/attempts/${attempt}/snapshots/upload-url`,{body:{fileName:`snapshot-${Date.now()}.png`,contentType:'image/png',sizeBytes:2048}});
    setSnapshotUrl(r.url); setNotice('Snapshot upload URL issued');
  }catch(e:any){setErr(e.message);}};
  const storeEvidence=async()=>{setErr('');setNotice('');try{
    const r:any=await api(`/api/evidence/attempts/${attempt}`,{body:{kind:0,contentType:'image/png',sizeBytes:24,checksum:null,detailJson:'{"source":"candidate-ui"}',dataBase64:btoa('demo-evidence-frame')}});
    setNotice(`Evidence stored: ${r.evidenceId?.slice(0,8)}…`);
    setEvidence(asArray(await api(`/api/evidence/attempts/${attempt}`)));
  }catch(e:any){setErr(e.message);}};
  const submit=async()=>{setErr('');
    try{
      await Promise.all(pendingSaves.current);
      pendingSaves.current=[];
      await api(`/api/attempts/${attempt}/submit`,{method:'POST'});
      try{const g:any=await api(`/api/attempts/${attempt}/report`,{method:'POST'});setReportId(g.reportId);}catch{/* report may already exist */}
      try{setResult(await api(`/api/reports/attempts/${attempt}/result`) ?? {totalScore:null,integrityScore:0,pending:true});}
      catch(e:any){
        // The result endpoint only serves published reports; 404 is expected
        // until the examiner publishes the report.
        if(/404|not found/i.test(e.message)) setResult({totalScore:null,integrityScore:0,pending:true});
        else {setErr(e.message);setResult({totalScore:null,integrityScore:0});}
      }
    }catch(e:any){setErr(e.message);}
    setAttempt('');
  };
  return <Stack gap="md"><Title order={2}>Take an exam</Title><Text c="dimmed">Normal browser · identity binding via attempt token</Text>
    {err&&<Alert color="red">{err}</Alert>}
    {notice&&<Alert color="green">{notice}</Alert>}
    <Paper withBorder p="md"><Stack gap="sm">
      <TextInput label="Access token" value={token} onChange={e=>{setTokenInput(e.currentTarget.value);saveToken(e.currentTarget.value);}} placeholder="Paste JWT from the main platform"/>
      <Button size="xs" onClick={()=>{const saved=getToken();setTokenInput(saved);saveToken(saved);}}>Use saved token</Button>
      <Group grow><TextInput label="Exam ID" value={examId} onChange={e=>setExamId(e.currentTarget.value)}/><TextInput label="Attempt token" value={attemptToken} onChange={e=>setAttemptToken(e.currentTarget.value)}/><TextInput label="Assignment ID" value={assignmentId} onChange={e=>setAssignmentId(e.currentTarget.value)}/></Group>
      <Group><Button onClick={load}>Load exam</Button>{exam&&!attempt&&<Button onClick={begin}>Start attempt</Button>}{attempt&&<Button color="green" onClick={submit}>Submit exam</Button>}</Group>
    </Stack></Paper>
    {exam&&<Paper withBorder p="md"><Group justify="space-between"><Title order={3}>{exam.title}</Title><Badge color="teal">{exam.durationMinutes} min</Badge></Group><Text c="dimmed" mb="md">{exam.instructions}</Text>
      {questions.map((q,i)=><Paper key={qid(q)} withBorder p="sm" mb="sm">
        <Text fw={600}>{i+1}. {q.text}</Text><Text size="xs" c="dimmed">{q.marks} marks · {typeNames[q.type] ?? q.type}</Text>
        {q.type===2
          ? <Radio.Group value={String(answerFor(q)?.value ?? '')} onChange={v=>void save(qid(q),{value:v==='true'})} mt="sm"><Radio value="true" label="True"/><Radio value="false" label="False"/></Radio.Group>
          : q.type===0
            ? (()=>{try{const opts=JSON.parse(q.optionsJson??'[]');return <Radio.Group value={String(answerFor(q)?.value ?? '')} onChange={v=>void save(qid(q),{value:v??''})} mt="sm">{opts.map((o:any)=><Radio key={o.id} value={o.id} label={o.text}/>)}</Radio.Group>;}catch{return null;}})()
            : q.type===1
              ? (()=>{try{const opts=JSON.parse(q.optionsJson??'[]');return <Checkbox.Group value={answerFor(q)?.values ?? []} onChange={v=>void save(qid(q),{values:v})} mt="sm">{opts.map((o:any)=><Checkbox key={o.id} value={o.id} label={o.text}/>)}</Checkbox.Group>;}catch{return null;}})()
              : <Textarea mt="sm" placeholder="Your answer" value={String(answerFor(q)?.value ?? '')} onChange={e=>void save(qid(q),{value:e.currentTarget.value})} autosize minRows={3}/>}
      </Paper>)}
    </Paper>}
    {attempt&&<Paper withBorder p="md"><Group justify="space-between"><Title order={4}>Proctoring signals & evidence</Title><Badge color="teal" variant="light">Attempt {attempt.slice(0,8)}…</Badge></Group>
      <Text size="sm" c="dimmed" mb="sm">Expose the identity, event, snapshot and evidence flows used by the proctor service.</Text>
      <Group mb="sm"><Button size="xs" variant="light" onClick={verify}>Verify identity</Button>
        <Button size="xs" variant="light" onClick={signal}>Record tab-blur event</Button>
        <Button size="xs" variant="light" onClick={requestSnapshot}>Snapshot upload URL</Button>
        <Button size="xs" variant="light" onClick={storeEvidence}>Store evidence frame</Button></Group>
      {snapshotUrl&&<Text size="xs" style={{wordBreak:'break-all'}}>PUT {snapshotUrl}</Text>}
      {evidence.length>0&&<Text size="sm" mt="sm">{evidence.length} evidence item(s) · kinds: {evidence.map(e=>e.kind).join(', ')}</Text>}
    </Paper>}
    {result&&<Paper withBorder p="md"><Title order={4} mb="sm">Result</Title>
      <Text fw={700} mb="xs">{result.totalScore??0}%</Text><Progress value={result.totalScore??0} mb="sm"/>
      <Text>{result.pending ? 'Result will appear here once the examiner publishes the report.' : `Integrity: ${result.integrityScore}/100 · Report: ${reportId.slice(0,8)}…`}</Text></Paper>}
  </Stack>;
}

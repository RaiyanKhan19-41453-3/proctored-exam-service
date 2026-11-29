import { useState } from 'react';
import { MantineProvider, createTheme } from '@mantine/core';
import { Notifications } from '@mantine/notifications';
import { BrowserRouter, Routes, Route, Navigate } from 'react-router-dom';
import { clearToken, getToken } from './api';
import { Layout } from './components/Layout';
import { Login } from './components/Login';
import { Dashboard } from './components/Dashboard';
import { ExamsPage } from './components/ExamsPage';
import { AssignmentsPage } from './components/AssignmentsPage';
import { CandidatePage } from './components/CandidatePage';
import { ReportsPage } from './components/ReportsPage';
import { ProctorPage } from './components/ProctorPage';

const theme=createTheme({primaryColor:'teal',fontFamily:'Inter, system-ui, sans-serif',defaultRadius:'md'});
export default function App(){
  const [token,setToken]=useState(getToken());
  const onLogin=()=>setToken(getToken());
  const onLogout=()=>{clearToken();setToken('');};
  return <MantineProvider theme={theme}><Notifications/><BrowserRouter>
    {!token ? <Routes>
      <Route path="/login" element={<Login onSuccess={onLogin}/>}/>
      <Route path="*" element={<Navigate to="/login" replace/>}/>
    </Routes> : <Layout onLogout={onLogout}><Routes>
      <Route path="/" element={<Dashboard/>}/>
      <Route path="/exams" element={<ExamsPage/>}/>
      <Route path="/assignments" element={<AssignmentsPage/>}/>
      <Route path="/take" element={<CandidatePage/>}/>
      <Route path="/reports" element={<ReportsPage/>}/>
      <Route path="/proctor" element={<ProctorPage/>}/>
      <Route path="/login" element={<Navigate to="/" replace/>}/>
      <Route path="*" element={<Navigate to="/"/>}/>
    </Routes></Layout>}
  </BrowserRouter></MantineProvider>;
}

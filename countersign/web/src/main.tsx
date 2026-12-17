import { QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, Route, Routes } from 'react-router-dom'
import { queries, signedIn } from './api'
import './index.css'
import Audit from './pages/Audit'
import Bench from './pages/Bench'
import Boxes from './pages/Boxes'
import Overview from './pages/Overview'
import Report from './pages/Report'
import Review from './pages/Review'
import Sample from './pages/Sample'
import Samples from './pages/Samples'
import SignInPage from './pages/SignIn'
import Shell from './Shell'
import { Fault, Toasts } from './ui'

const Inside = () => (signedIn() ? <Shell /> : <Navigate to="/sign-in" replace />)

createRoot(document.getElementById('root')!).render(
  <StrictMode>
    <QueryClientProvider client={queries}>
      <Fault>
        <Toasts>
          <BrowserRouter>
            <Routes>
              <Route path="/sign-in" element={<SignInPage />} />
              <Route element={<Inside />}>
                <Route index element={<Overview />} />
                <Route path="samples" element={<Samples />} />
                <Route path="samples/:id" element={<Sample />} />
                <Route path="bench/:id?" element={<Bench />} />
                <Route path="review" element={<Review />} />
                <Route path="boxes" element={<Boxes />} />
                <Route path="audit" element={<Audit />} />
                <Route path="report" element={<Report />} />
                <Route path="*" element={<Navigate to="/" replace />} />
              </Route>
            </Routes>
          </BrowserRouter>
        </Toasts>
      </Fault>
    </QueryClientProvider>
  </StrictMode>,
)

import { QueryClientProvider } from '@tanstack/react-query'
import { StrictMode } from 'react'
import { createRoot } from 'react-dom/client'
import { BrowserRouter, Navigate, Route, Routes, useLocation } from 'react-router-dom'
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
import { Fault, LinkButton, Page, Toasts } from './ui'

/** Somebody who opened a link to one test gets that test after signing in. */
function Inside() {
  const { pathname, search } = useLocation()
  return signedIn() ? <Shell /> : <Navigate to="/sign-in" replace state={{ back: pathname + search }} />
}

const Nowhere = () => (
  <Page title="There is no page here" lead="The address may be old, or copied with a letter missing.">
    <LinkButton to="/">Go to the overview</LinkButton>
  </Page>
)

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
                <Route path="*" element={<Nowhere />} />
              </Route>
            </Routes>
          </BrowserRouter>
        </Toasts>
      </Fault>
    </QueryClientProvider>
  </StrictMode>,
)

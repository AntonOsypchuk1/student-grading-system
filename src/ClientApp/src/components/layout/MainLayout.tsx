import React from "react";
import {Outlet, useMatch} from "react-router-dom";
import styled from 'styled-components';
import Navbar from "./Navbar";
import Footer from "./Footer";
import {useAuthContext} from "../../auth/AuthProvider";
import {Sidebar} from "./Sidebar";
import {NavigationProvider} from "../../context/NavigationContext.tsx";
import {SubNavbar} from "./SubNavbar.tsx";

const LayoutWrapper = styled.div`
    min-height: 100vh;
    background-color: ${props => props.theme.colors.gray[50]};
`;

const Container = styled.div`
    display: flex;
    max-width: 1280px;
    margin: 0 auto;
    padding: 2rem 1rem;
    height: 95vh;

    @media (max-width: 640px) {
        flex-direction: column;
        gap: 1rem;
        height: auto;
    }
`;

const Main = styled.main<{$coursePage: boolean}>`
    flex-grow: 1;
    min-width: 0;
    margin-left: 2rem;
    padding: 1rem;
    border-radius: 1rem;
    border: 1px solid ${props => props.theme.colors.gray[300]};
    max-height: 88vh;
    overflow: ${p => p.$coursePage ? 'auto' : 'visible'};

    @media (max-width: 640px) {
        margin-left: 0;
        max-height: none;
    }
`;

const MainLayout: React.FC = () => {
  const {user} = useAuthContext();
  const coursePage = useMatch('/courses/:courseId/*');
  const assignmentPage = useMatch('/assignments/:assignmentId/*');
  const showCourseBreadcrumbs = Boolean(coursePage && coursePage.params.courseId !== 'new');

  return (
    <NavigationProvider>
      <LayoutWrapper>
        <Navbar/>
        <Container>
          {user && (
            <Sidebar/>
          )}
          <Main $coursePage={showCourseBreadcrumbs}>
            {!showCourseBreadcrumbs && !assignmentPage && <SubNavbar/>}
            <Outlet/>
          </Main>
        </Container>
        <Footer/>
      </LayoutWrapper>
    </NavigationProvider>
  );
};

export default MainLayout;

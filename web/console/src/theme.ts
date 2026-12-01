import { createTheme } from '@mui/material/styles'

// โทน control room: steel + ดำ + แดง alarm สำหรับสิ่งที่ต้องให้คนตัดสินใจ
export const theme = createTheme({
  palette: {
    mode: 'light',
    primary: { main: '#0d0f11' },
    error: { main: '#e8251a' },
    success: { main: '#157a42' },
    warning: { main: '#9a5500' },
    background: { default: '#eef1f3', paper: '#ffffff' },
    divider: '#c9d0d6'
  },
  shape: { borderRadius: 8 },
  typography: {
    fontFamily: 'Inter, "IBM Plex Sans Thai", system-ui, sans-serif',
    h5: { fontWeight: 700, letterSpacing: '-0.02em' },
    h6: { fontWeight: 700, letterSpacing: '-0.01em' },
    button: { textTransform: 'none', fontWeight: 600 }
  },
  components: {
    MuiAppBar: { styleOverrides: { root: { backgroundColor: '#d5dbe0', color: '#0d0f11', boxShadow: 'none' } } },
    MuiPaper: { defaultProps: { variant: 'outlined' } },
    MuiTableCell: { styleOverrides: { head: { fontWeight: 600, color: '#4d575f', whiteSpace: 'nowrap' } } },
    MuiChip: { styleOverrides: { root: { fontWeight: 600 } } }
  }
})

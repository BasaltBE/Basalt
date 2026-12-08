set(callstackSource "${tracy_SOURCE_DIR}/public/client/TracyCallstack.cpp")
file(READ "${callstackSource}" callstack)

set(original [=[    if( SymInitialize( GetCurrentProcess(), NULL, TRUE ) == FALSE )
    {
        SymError( "SymInitialize", GetLastError() );
    }]=])
set(replacement [=[    // A concurrent module load can return STATUS_INFO_LENGTH_MISMATCH.
    DWORD symbolError = ERROR_SUCCESS;
    BOOL symbolsInitialized = FALSE;
    for( int attempt = 0; attempt < 5; ++attempt )
    {
        symbolsInitialized = SymInitialize( GetCurrentProcess(), NULL, TRUE );
        if( symbolsInitialized ) break;
        symbolError = GetLastError();
        if( symbolError != 0xC0000004u ) break;
    }
    if( symbolsInitialized == FALSE )
    {
        SymError( "SymInitialize", symbolError );
    }]=])

string(FIND "${callstack}" "${replacement}" replacementIndex)
if(replacementIndex EQUAL -1)
    string(FIND "${callstack}" "${original}" originalIndex)
    if(originalIndex EQUAL -1)
        message(FATAL_ERROR "The Tracy 0.15.0 symbol initialization code changed.")
    endif()
    string(REPLACE "${original}" "${replacement}" callstack "${callstack}")
    file(WRITE "${callstackSource}" "${callstack}")
endif()

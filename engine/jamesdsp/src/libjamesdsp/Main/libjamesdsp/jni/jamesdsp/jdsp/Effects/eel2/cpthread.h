#ifndef __CPTHREAD_H__
#define __CPTHREAD_H__
#ifdef _WIN32
#include <stdbool.h>
#define WIN32_LEAN_AND_MEAN
#define NOMINMAX
#include <windows.h>
#include <time.h>
/* own names, so that they never meet a toolchain's own pthreads */
#define pthread_exit jdsp_pthread_exit
#define pthread_cond_broadcast jdsp_pthread_cond_broadcast
#define pthread_cond_destroy jdsp_pthread_cond_destroy
#define pthread_cond_init jdsp_pthread_cond_init
#define pthread_cond_signal jdsp_pthread_cond_signal
#define pthread_cond_timedwait jdsp_pthread_cond_timedwait
#define pthread_cond_wait jdsp_pthread_cond_wait
#define pthread_create jdsp_pthread_create
#define pthread_detach jdsp_pthread_detach
#define pthread_join jdsp_pthread_join
#define pthread_mutex_destroy jdsp_pthread_mutex_destroy
#define pthread_mutex_init jdsp_pthread_mutex_init
#define pthread_mutex_lock jdsp_pthread_mutex_lock
#define pthread_mutex_unlock jdsp_pthread_mutex_unlock
#define pthread_rwlock_destroy jdsp_pthread_rwlock_destroy
#define pthread_rwlock_init jdsp_pthread_rwlock_init
#define pthread_rwlock_rdlock jdsp_pthread_rwlock_rdlock
#define pthread_rwlock_tryrdlock jdsp_pthread_rwlock_tryrdlock
#define pthread_rwlock_trywrlock jdsp_pthread_rwlock_trywrlock
#define pthread_rwlock_unlock jdsp_pthread_rwlock_unlock
#define pthread_rwlock_wrlock jdsp_pthread_rwlock_wrlock
typedef void pthread_attr_t;
typedef CRITICAL_SECTION pthread_mutex_t;
typedef int pthread_mutexattr_t;
#define PTHREAD_MUTEX_RECURSIVE 1
#define PTHREAD_MUTEX_INITIALIZER {(PRTL_CRITICAL_SECTION_DEBUG)-1, -1, 0, 0, 0, 0}
#define pthread_mutexattr_init(a) (*(a) = 0, 0)
#define pthread_mutexattr_settype(a, t) (*(a) = (t), 0)
#define pthread_mutexattr_destroy(a) ((void)(a), 0)
typedef void pthread_condattr_t;
typedef void pthread_rwlockattr_t;
typedef HANDLE pthread_t;
typedef CONDITION_VARIABLE pthread_cond_t;
typedef struct
{
	SRWLOCK lock;
	bool    exclusive;
} pthread_rwlock_t;
int pthread_create(pthread_t *thread, const pthread_attr_t *attr, void *(*start_routine)(void *), void *arg);
void pthread_exit(void *value_ptr);
int pthread_join(pthread_t thread, void **value_ptr);
int pthread_detach(pthread_t);

int pthread_mutex_init(pthread_mutex_t *mutex, pthread_mutexattr_t *attr);
int pthread_mutex_destroy(pthread_mutex_t *mutex);
int pthread_mutex_lock(pthread_mutex_t *mutex);
int pthread_mutex_unlock(pthread_mutex_t *mutex);

int pthread_cond_init(pthread_cond_t *cond, pthread_condattr_t *attr);
int pthread_cond_destroy(pthread_cond_t *cond);
int pthread_cond_wait(pthread_cond_t *cond, pthread_mutex_t *mutex);
int pthread_cond_timedwait(pthread_cond_t *cond, pthread_mutex_t *mutex, const struct timespec *abstime);
int pthread_cond_signal(pthread_cond_t *cond);
int pthread_cond_broadcast(pthread_cond_t *cond);

int pthread_rwlock_init(pthread_rwlock_t *rwlock, const pthread_rwlockattr_t *attr);
int pthread_rwlock_destroy(pthread_rwlock_t *rwlock);
int pthread_rwlock_rdlock(pthread_rwlock_t *rwlock);
int pthread_rwlock_tryrdlock(pthread_rwlock_t *rwlock);
int pthread_rwlock_wrlock(pthread_rwlock_t *rwlock);
int pthread_rwlock_trywrlock(pthread_rwlock_t  *rwlock);
int pthread_rwlock_unlock(pthread_rwlock_t *rwlock);
#else
#include <pthread.h>
#endif
#endif /* __CPTHREAD_H__ */

//
// Copyright (c) 2004-2024 Jaroslaw Kowalski <jaak@jkowalski.net>, Kim Christensen, Julian Verdurmen
//
// All rights reserved.
//
// Redistribution and use in source and binary forms, with or without
// modification, are permitted provided that the following conditions
// are met:
//
// * Redistributions of source code must retain the above copyright notice,
//   this list of conditions and the following disclaimer.
//
// * Redistributions in binary form must reproduce the above copyright notice,
//   this list of conditions and the following disclaimer in the documentation
//   and/or other materials provided with the distribution.
//
// * Neither the name of Jaroslaw Kowalski nor the names of its
//   contributors may be used to endorse or promote products derived from this
//   software without specific prior written permission.
//
// THIS SOFTWARE IS PROVIDED BY THE COPYRIGHT HOLDERS AND CONTRIBUTORS "AS IS"
// AND ANY EXPRESS OR IMPLIED WARRANTIES, INCLUDING, BUT NOT LIMITED TO, THE
// IMPLIED WARRANTIES OF MERCHANTABILITY AND FITNESS FOR A PARTICULAR PURPOSE
// ARE DISCLAIMED. IN NO EVENT SHALL THE COPYRIGHT OWNER OR CONTRIBUTORS BE
// LIABLE FOR ANY DIRECT, INDIRECT, INCIDENTAL, SPECIAL, EXEMPLARY, OR
// CONSEQUENTIAL DAMAGES (INCLUDING, BUT NOT LIMITED TO, PROCUREMENT OF
// SUBSTITUTE GOODS OR SERVICES; LOSS OF USE, DATA, OR PROFITS; OR BUSINESS
// INTERRUPTION) HOWEVER CAUSED AND ON ANY THEORY OF LIABILITY, WHETHER IN
// CONTRACT, STRICT LIABILITY, OR TORT (INCLUDING NEGLIGENCE OR OTHERWISE)
// ARISING IN ANY WAY OUT OF THE USE OF THIS SOFTWARE, EVEN IF ADVISED OF
// THE POSSIBILITY OF SUCH DAMAGE.
//

namespace NLog.Internal
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Linq.Expressions;
    using System.Reflection;

    /// <summary>
    /// Reflection helpers.
    /// </summary>
    internal static class ReflectionHelpers
    {
        /// <summary>
        /// Is this a static class?
        /// </summary>
        /// <param name="type"></param>
        /// <returns></returns>
        /// <remarks>This is a work around, as Type doesn't have this property.
        /// From: https://stackoverflow.com/questions/1175888/determine-if-a-type-is-static
        /// </remarks>
        public static bool IsStaticClass(this Type type)
        {
            return type.IsClass && type.IsAbstract && type.IsSealed;
        }

        /// <summary>
        /// Optimized delegate for calling MethodInfo
        /// </summary>
        /// <param name="target">Object instance, use null for static methods.</param>
        /// <param name="arguments">Complete list of parameters that matches the method, including optional/default parameters.</param>
        public delegate object? LateBoundMethod(object target, object?[] arguments);

        /// <summary>
        /// Creates an optimized delegate for calling the MethodInfo using Expression-Trees
        /// </summary>
        /// <param name="methodInfo">Method to optimize</param>
        /// <returns>Optimized delegate for invoking the MethodInfo</returns>
        public static LateBoundMethod CreateLateBoundMethod(MethodInfo methodInfo)
        {
#if NETSTANDARD2_1_OR_GREATER || NET
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
                return (target, args) =>
                {
                    try
                    {
                        return methodInfo.Invoke(target, args);
                    }
                    catch (TargetInvocationException ex)
                    {
                        if (ex.InnerException != null)
                            throw ex.InnerException;
                        throw;
                    }
                };
            }
#endif

            return CompileLateBoundMethod(methodInfo);
        }

        public static Func<object, TProperty>? TryCreatePropertyGetter<TProperty>(MethodInfo getterMethod)
        {
#if NETSTANDARD2_1_OR_GREATER || NET
            if (!System.Runtime.CompilerServices.RuntimeFeature.IsDynamicCodeSupported)
            {
                return null;
            }
#endif
            if (getterMethod.DeclaringType is null)
            {
                return null;
            }

            try
            {
                var instanceParameter = Expression.Parameter(typeof(object), "instance");
                var instanceCast = getterMethod.IsStatic ? null : Expression.Convert(instanceParameter, getterMethod.DeclaringType);
                Expression methodCall = Expression.Call(instanceCast, getterMethod);
                if (methodCall.Type != typeof(TProperty))
                {
                    methodCall = Expression.Convert(methodCall, typeof(TProperty));
                }

                return Expression.Lambda<Func<object, TProperty>>(methodCall, instanceParameter).Compile();
            }
            catch
            {
                return null;
            }
        }

        private static LateBoundMethod CompileLateBoundMethod(MethodInfo methodInfo)
        {
            var instanceParameter = Expression.Parameter(typeof(object), "instance");
            var parametersParameter = Expression.Parameter(typeof(object[]), "parameters");

            var parameterExpressions = BuildParameterList(methodInfo, parametersParameter);
            var methodCall = BuildMethodCall(methodInfo, instanceParameter, parameterExpressions);

            // ((TInstance)instance).Method((T0)parameters[0], (T1)parameters[1], ...)
            if (methodCall.Type == typeof(void))
            {
                var lambda = Expression.Lambda<Action<object, object?[]>>(
                        methodCall, instanceParameter, parametersParameter);

                Action<object, object?[]> execute = lambda.Compile();
                return (instance, parameters) =>
                {
                    execute(instance, parameters);
                    return null;    // There is no return-type, so we return null-object
                };
            }
            else
            {
                var castMethodCall = Expression.Convert(methodCall, typeof(object));
                var lambda = Expression.Lambda<LateBoundMethod>(
                    castMethodCall, instanceParameter, parametersParameter);

                return lambda.Compile();
            }
        }

        private static IEnumerable<Expression> BuildParameterList(MethodBase methodInfo, ParameterExpression parametersParameter)
        {
            var paramInfos = methodInfo.GetParameters();
            var parameterExpressions = new Expression[paramInfos.Length];
            for (int i = 0; i < paramInfos.Length; i++)
            {
                // (Ti)parameters[i]
                var valueObj = Expression.ArrayIndex(parametersParameter, Expression.Constant(i));
                var valueCast = CreateParameterExpression(paramInfos[i], valueObj);
                parameterExpressions[i] = valueCast;
            }

            return parameterExpressions;
        }

        private static MethodCallExpression BuildMethodCall(MethodInfo methodInfo, ParameterExpression instanceParameter, IEnumerable<Expression> parameterExpressions)
        {
            // non-instance for static method, or ((TInstance)instance)
            var instanceCast = methodInfo.IsStatic ? null : Expression.Convert(instanceParameter, methodInfo.DeclaringType);

            // static invoke or ((TInstance)instance).Method
            var methodCall = Expression.Call(instanceCast, methodInfo, parameterExpressions);
            return methodCall;
        }

        private static UnaryExpression CreateParameterExpression(ParameterInfo parameterInfo, Expression expression)
        {
            Type parameterType = parameterInfo.ParameterType;
            if (parameterType.IsByRef)
                parameterType = parameterType.GetElementType() ?? parameterType;

            var valueCast = Expression.Convert(expression, parameterType);
            return valueCast;
        }

        public static TAttr? GetFirstCustomAttribute<TAttr>(this Type type) where TAttr : Attribute
        {
            return Attribute.GetCustomAttributes(type, typeof(TAttr)).FirstOrDefault() as TAttr;
        }

        public static TAttr? GetFirstCustomAttribute<TAttr>(this PropertyInfo info)
             where TAttr : Attribute
        {
            return Attribute.GetCustomAttributes(info, typeof(TAttr)).FirstOrDefault() as TAttr;
        }

        public static TAttr? GetFirstCustomAttribute<TAttr>(this Assembly assembly)
            where TAttr : Attribute
        {
            return Attribute.GetCustomAttributes(assembly, typeof(TAttr)).FirstOrDefault() as TAttr;
        }

        public static IEnumerable<TAttr> GetCustomAttributes<TAttr>(this Type type, bool inherit) where TAttr : Attribute
        {
            return (TAttr[])type.GetCustomAttributes(typeof(TAttr), inherit);
        }

        public static bool IsValidPublicProperty(this PropertyInfo? p)
        {
            return p != null && p.CanRead && p.GetIndexParameters().Length == 0 && p.GetGetMethod() != null;
        }

        public static object? GetPropertyValue(this PropertyInfo p, object instance)
        {
#if !NET35 && !NET40
            return p.GetValue(instance);
#else
            return p.GetGetMethod().Invoke(instance, null);
#endif
        }
    }
}
